using CheckingService.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

namespace CheckingService.Data.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261220000000_RechecksManualPhotoHistory")]
public class RechecksManualPhotoHistory : Migration
{
    protected override void Up(MigrationBuilder m)
    {
        m.DropIndex("IX_CheckRequests_SubmissionId", "CheckRequests");
        m.CreateIndex("IX_CheckRequests_SubmissionId", "CheckRequests", "SubmissionId");
        m.AddColumn<string>("ModeratorComment", "CheckRequests", type: "text", nullable: false, defaultValue: "");
        m.AddColumn<int>("Attempt", "CheckRequests", type: "integer", nullable: false, defaultValue: 1);
        m.AddColumn<bool>("IsSuperseded", "CheckResults", type: "boolean", nullable: false, defaultValue: false);
        m.AddColumn<bool>("IsManual", "Submissions", type: "boolean", nullable: false, defaultValue: false);
        m.AddColumn<string>("ManualNote", "Submissions", type: "text", nullable: false, defaultValue: "");
        m.CreateTable("SubmissionPhotoVersions", table => new
        {
            Id = table.Column<int>(type: "integer", nullable: false)
                .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
            SubmissionId = table.Column<int>(type: "integer", nullable: false),
            FileName = table.Column<string>(type: "text", nullable: false),
            CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
        }, constraints: table =>
        {
            table.PrimaryKey("PK_SubmissionPhotoVersions", x => x.Id);
            table.ForeignKey("FK_SubmissionPhotoVersions_Submissions_SubmissionId",
                x => x.SubmissionId, "Submissions", "Id", onDelete: ReferentialAction.Restrict);
        });
        m.CreateIndex("IX_SubmissionPhotoVersions_SubmissionId", "SubmissionPhotoVersions", "SubmissionId");
        // Текущее фото существующих решений тоже становится первой версией истории.
        m.Sql("""
            INSERT INTO "SubmissionPhotoVersions" ("SubmissionId", "FileName", "CreatedAt")
            SELECT "Id", "PhotoPath", "CreatedAt" FROM "Submissions" WHERE "PhotoPath" IS NOT NULL;
            """);
    }

    protected override void Down(MigrationBuilder m)
    {
        m.DropTable("SubmissionPhotoVersions");
        m.DropColumn("ManualNote", "Submissions");
        m.DropColumn("IsManual", "Submissions");
        m.DropColumn("IsSuperseded", "CheckResults");
        m.DropColumn("Attempt", "CheckRequests");
        m.DropColumn("ModeratorComment", "CheckRequests");
        m.DropIndex("IX_CheckRequests_SubmissionId", "CheckRequests");
        m.CreateIndex("IX_CheckRequests_SubmissionId", "CheckRequests", "SubmissionId", unique: true);
    }
}

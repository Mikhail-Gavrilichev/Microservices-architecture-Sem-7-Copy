using CheckingService.Models;
using Microsoft.EntityFrameworkCore;

namespace CheckingService.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Submission> Submissions => Set<Submission>();
    public DbSet<CheckRequest> CheckRequests => Set<CheckRequest>();
    public DbSet<Judge> Judges => Set<Judge>();
    public DbSet<CheckResult> CheckResults => Set<CheckResult>();
    public DbSet<SubmissionPhotoVersion> SubmissionPhotoVersions => Set<SubmissionPhotoVersion>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Submission>().HasIndex(x => x.FormId).IsUnique().HasFilter("\"GameName\" IS NOT NULL");
        modelBuilder.Entity<Submission>().HasIndex(x => x.ManualIdempotencyKey).IsUnique()
            .HasFilter("\"ManualIdempotencyKey\" IS NOT NULL");
        modelBuilder.Entity<Submission>().Property(x => x.Status).HasConversion<string>().HasMaxLength(30);
        modelBuilder.Entity<CheckRequest>().Property(x => x.Status).HasConversion<string>().HasMaxLength(30);
        modelBuilder.Entity<Judge>().Property(x => x.Role).HasConversion<string>().HasMaxLength(30);

        modelBuilder.Entity<CheckRequest>().HasOne(x => x.Submission).WithMany()
            .HasForeignKey(x => x.SubmissionId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<CheckRequest>().HasOne(x => x.Judge).WithMany()
            .HasForeignKey(x => x.JudgeId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<CheckResult>().HasOne(x => x.CheckRequest).WithOne()
            .HasForeignKey<CheckResult>(x => x.CheckRequestId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<SubmissionPhotoVersion>().HasOne(x => x.Submission).WithMany()
            .HasForeignKey(x => x.SubmissionId).OnDelete(DeleteBehavior.Restrict);

        // Перепроверка создаёт новую заявку по тому же решению; история старых проверок сохраняется.
        modelBuilder.Entity<CheckRequest>().HasIndex(x => x.SubmissionId);
        modelBuilder.Entity<CheckRequest>().HasIndex(x => x.JudgeId).IsUnique()
            .HasFilter("\"JudgeId\" IS NOT NULL AND \"Status\" IN ('Assigned', 'Accepted', 'Escalated')");
        // Частичный индекс дедлайнов для периодического поиска просроченных назначений:
        // только работы в ожидании начала проверки у конкретного судьи.
        modelBuilder.Entity<CheckRequest>().HasIndex(x => x.StartDeadlineAt)
            .HasFilter("\"StartDeadlineAt\" IS NOT NULL AND \"JudgeId\" IS NOT NULL AND \"Status\" IN ('Assigned', 'Accepted', 'Escalated')");
        modelBuilder.Entity<CheckResult>().HasIndex(x => x.CheckRequestId).IsUnique();
    }

    // Блокировка строки на время транзакции: общая точка для сервиса проверки и диспетчера.
    public Task<Submission?> LockSubmission(int id) =>
        Submissions.FromSqlInterpolated($"SELECT * FROM \"Submissions\" WHERE \"Id\" = {id} FOR UPDATE").SingleOrDefaultAsync();

    public Task<Judge?> LockJudge(int id) =>
        Judges.FromSqlInterpolated($"SELECT * FROM \"Judges\" WHERE \"Id\" = {id} FOR UPDATE")
            .AsNoTracking().SingleOrDefaultAsync();
}

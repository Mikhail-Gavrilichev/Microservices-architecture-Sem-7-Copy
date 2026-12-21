using GameFormsService.Data;
using GameFormsService.Models;
using Microsoft.EntityFrameworkCore;

namespace GameFormsService.Services;

public record PrintableForm(int FormId, int TaskId, string TaskTitle, string Condition, int Points, FormStatus Status);

public record PrintableSet(
    int SetId,
    int GameId,
    string GameName,
    string TeamId,
    FormSetStatus Status,
    string Rules,
    string FormRules,
    DateTime GeneratedAt,
    IReadOnlyList<PrintableForm> Forms);

/// <summary>
/// Собирает данные для печати комплекта и кэширует готовый документ, чтобы повторные
/// нажатия «Печать» и массовая печать не пересобирали одни и те же бланки.
/// </summary>
public class PrintService(AppDbContext db, BoundedPrintCache<PrintableSet> cache)
{
    public async Task<(PrintableSet Document, bool CacheHit)> GetSet(int setId)
    {
        var hit = cache.TryGet(setId, out var cached, out var version);
        if (hit && cached != null && await IsStillCurrent(setId, cached))
            return (cached, true);
        // Локальный кэш живёт только в этом процессе: инвалидация на другой реплике
        // его не чистит. Поэтому каждый HIT сверяется с общей БД (см. IsStillCurrent),
        // а при расхождении документ пересобирается. Redis для этого не требуется.

        var set = await db.FormSets.AsNoTracking()
            .Where(x => x.Id == setId)
            .Select(x => new
            {
                x.Id, x.GameId, GameName = x.Game.Name, x.TeamId, x.Status,
                x.Game.Rules, x.Game.FormRules
            })
            .FirstOrDefaultAsync();
        if (set == null)
            throw new BusinessException(404, "Набор форм не найден.");

        var forms = await db.Forms.AsNoTracking()
            .Where(x => x.FormSetId == setId)
            .OrderBy(x => x.Id)
            .Select(x => new PrintableForm(
                x.Id, x.TaskId, x.Task.Title, x.Task.Condition, x.Task.Points, x.Status))
            .ToListAsync();

        var document = new PrintableSet(
            set.Id, set.GameId, set.GameName, set.TeamId, set.Status,
            set.Rules, set.FormRules, DateTime.UtcNow, forms);
        cache.TrySet(setId, version, document);
        return (document, false);
    }

    /// <summary>
    /// Подпись комплекта в общей БД: статус комплекта и состав/статусы форм.
    /// Содержимое документа (правила игры, условия и баллы задач) после генерации
    /// комплектов API не меняет — те же блокировки игры, что запрещают правки задач и правил;
    /// изменяемыми остаются только состав, статусы форм и статус комплекта, что подпись и покрывает.
    /// </summary>
    private async Task<bool> IsStillCurrent(int setId, PrintableSet cached)
    {
        var status = await db.FormSets.AsNoTracking()
            .Where(x => x.Id == setId)
            .Select(x => (FormSetStatus?)x.Status)
            .FirstOrDefaultAsync();
        if (status == null || status.Value != cached.Status) return false;
        var forms = await db.Forms.AsNoTracking()
            .Where(x => x.FormSetId == setId)
            .OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.TaskId, x.Status })
            .ToListAsync();
        return forms.Count == cached.Forms.Count
            && forms.Zip(cached.Forms).All(pair =>
                pair.First.Id == pair.Second.FormId
                && pair.First.TaskId == pair.Second.TaskId
                && pair.First.Status == pair.Second.Status);
    }
}

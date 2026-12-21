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
        if (cache.TryGet(setId, out var cached, out var version) && cached != null)
            return (cached, true);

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
}

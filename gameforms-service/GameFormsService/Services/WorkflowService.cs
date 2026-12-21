using System.Data;
using GameFormsService.Data;
using GameFormsService.Models;
using Microsoft.EntityFrameworkCore;
using TaskStatus = GameFormsService.Models.TaskStatus;

namespace GameFormsService.Services;

public class BusinessException(int statusCode, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
}

public class WorkflowService(AppDbContext db, BoundedPrintCache<PrintableSet>? printCache = null)
{
    private static BusinessException Bad(string message) => new(400, message);
    private static BusinessException Conflict(string message) => new(409, message);
    private static BusinessException Missing(string what) => new(404, $"{what} не найден(а).");
    private void InvalidatePrintCache(int setId) => printCache?.Invalidate(setId);

    private Task<GameTask?> LockTask(int id) =>
        db.Tasks.FromSqlInterpolated($"SELECT * FROM \"Tasks\" WHERE \"Id\" = {id} FOR UPDATE").SingleOrDefaultAsync();

    // Общая блокировка строки игры для обеих правок правил и публикации. Reload внутри той же
    // транзакции исключает устаревшие значения, если DbContext уже отслеживал эту сущность.
    private async Task<Game?> LockGame(int id, CancellationToken cancellationToken)
    {
        var wasTracked = db.Games.Local.Any(x => x.Id == id);
        var game = await db.Games.FromSqlInterpolated($"SELECT * FROM \"Games\" WHERE \"Id\" = {id} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);
        if (game is not null && wasTracked) await db.Entry(game).ReloadAsync(cancellationToken);
        return game;
    }

    // Общая блокировка строки комплекта: проверка статуса и смена состава/статуса комплекта
    // (CreateForm, DeleteForm, PrepareSet, PrepareForm, PrintForm, PrintSet, IssueSet) выполняются последовательно.
    private Task<FormSet?> LockFormSet(int id) =>
        db.FormSets.FromSqlInterpolated($"SELECT * FROM \"FormSets\" WHERE \"Id\" = {id} FOR UPDATE").SingleOrDefaultAsync();

    public async Task<Game> CreateGame(CreateGameRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name)) throw Bad("Название игры обязательно.");
        var game = new Game { Name = request.Name.Trim(), Description = request.Description?.Trim() ?? "" };
        db.Games.Add(game);
        await db.SaveChangesAsync();
        return game;
    }

    public async Task<Game> UpdateGameText(int id, string value, bool formRules,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted, cancellationToken);
        var game = await LockGame(id, cancellationToken) ?? throw Missing("Игра");
        if (game.Status != GameStatus.Draft) throw Conflict("Правила опубликованной игры менять нельзя.");
        if (await db.FormSets.AnyAsync(x => x.GameId == id, cancellationToken))
            throw Conflict("После генерации комплектов правки правил игры запрещены: бланки уже могут быть напечатаны.");
        if (formRules) game.FormRules = value.Trim(); else game.Rules = value.Trim();
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return game;
    }

    public async Task<Game> PublishGame(int id, CancellationToken cancellationToken = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted, cancellationToken);
        var game = await LockGame(id, cancellationToken) ?? throw Missing("Игра");
        if (string.IsNullOrWhiteSpace(game.Name)) throw Bad("Нельзя опубликовать игру без названия.");
        if (game.Status != GameStatus.Draft) throw Conflict("Игра уже опубликована.");
        game.Status = GameStatus.Published;
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return game;
    }

    public async Task<GameTask> CreateTask(CreateTaskRequest request)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        _ = await LockGame(request.GameId, default) ?? throw Missing("Игра");
        if (await db.FormSets.AnyAsync(x => x.GameId == request.GameId))
            throw Conflict("После генерации комплектов добавлять задачи в игру нельзя: бланки уже могут быть напечатаны.");
        if (string.IsNullOrWhiteSpace(request.Title)) throw Bad("Название задачи обязательно.");
        var task = new GameTask
        {
            GameId = request.GameId, Title = request.Title.Trim(),
            Condition = request.Condition?.Trim() ?? "", CorrectAnswer = request.CorrectAnswer?.Trim() ?? "",
            Points = request.Points
        };
        db.Tasks.Add(task);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return task;
    }

    public async Task<GameTask> EditTask(int id, EditTaskRequest request)
    {
        // Сначала узнаём игру задачи, затем берём LockGame перед LockTask для единого порядка блокировок.
        var gameId = await db.Tasks.AsNoTracking().Where(x => x.Id == id).Select(x => (int?)x.GameId).FirstOrDefaultAsync()
            ?? throw Missing("Задача");
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        _ = await LockGame(gameId, default) ?? throw Missing("Игра");
        var task = await LockTask(id) ?? throw Missing("Задача");
        if (task.Status != TaskStatus.Draft) throw Conflict("Для редактирования сначала снимите задачу с публикации.");
        if (await db.FormSets.AnyAsync(x => x.GameId == task.GameId))
            throw Conflict("После генерации комплектов редактировать задачи нельзя: бланки уже могут быть напечатаны.");
        if (string.IsNullOrWhiteSpace(request.Title)) throw Bad("Название задачи обязательно.");
        task.Title = request.Title.Trim();
        task.Condition = request.Condition?.Trim() ?? "";
        task.Points = request.Points;
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return task;
    }

    public async Task<GameTask> ChangeAnswer(int id, string answer)
    {
        var gameId = await db.Tasks.AsNoTracking().Where(x => x.Id == id).Select(x => (int?)x.GameId).FirstOrDefaultAsync()
            ?? throw Missing("Задача");
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        _ = await LockGame(gameId, default) ?? throw Missing("Игра");
        var task = await LockTask(id) ?? throw Missing("Задача");
        if (task.Status != TaskStatus.Draft) throw Conflict("Для изменения ответа сначала снимите задачу с публикации.");
        if (await db.FormSets.AnyAsync(x => x.GameId == task.GameId))
            throw Conflict("После генерации комплектов менять эталонные ответы нельзя: бланки уже могут быть напечатаны.");
        task.CorrectAnswer = answer.Trim();
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return task;
    }

    public async Task<GameTask> PublishTask(int id)
    {
        var gameId = await db.Tasks.AsNoTracking().Where(x => x.Id == id).Select(x => (int?)x.GameId).FirstOrDefaultAsync()
            ?? throw Missing("Задача");
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        _ = await LockGame(gameId, default) ?? throw Missing("Игра");
        var task = await LockTask(id) ?? throw Missing("Задача");
        if (task.Status != TaskStatus.Draft) throw Conflict("Задача уже опубликована.");
        if (await db.FormSets.AnyAsync(x => x.GameId == task.GameId))
            throw Conflict("После генерации комплектов менять состав задач нельзя: бланки уже могут быть напечатаны.");
        if (string.IsNullOrWhiteSpace(task.Condition) || string.IsNullOrWhiteSpace(task.CorrectAnswer))
            throw Bad("Для публикации нужны условие и правильный ответ.");
        task.Status = TaskStatus.Published;
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return task;
    }

    public async Task<GameTask> UnpublishTask(int id)
    {
        var gameId = await db.Tasks.AsNoTracking().Where(x => x.Id == id).Select(x => (int?)x.GameId).FirstOrDefaultAsync()
            ?? throw Missing("Задача");
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        _ = await LockGame(gameId, default) ?? throw Missing("Игра");
        var task = await LockTask(id) ?? throw Missing("Задача");
        if (task.Status != TaskStatus.Published) throw Conflict("Задача уже в черновике.");
        if (await db.FormSets.AnyAsync(x => x.GameId == task.GameId))
            throw Conflict("После генерации комплектов снимать задачи с публикации нельзя: бланки уже могут быть напечатаны.");
        if (await db.Forms.AnyAsync(x => x.TaskId == id)) throw Conflict("Задача назначена форме; снять с публикации нельзя.");
        task.Status = TaskStatus.Draft;
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return task;
    }

    public async Task<List<FormSet>> GenerateSets(GenerateFormSetsRequest request)
    {
        var teams = request.TeamIds.Select(x => x?.Trim() ?? "").ToList();
        if (teams.Count == 0 || teams.Any(x => x.Length == 0 || x.Length > 100))
            throw Bad("Укажите хотя бы один TeamId длиной до 100 символов.");
        if (teams.Distinct(StringComparer.OrdinalIgnoreCase).Count() != teams.Count)
            throw Bad("TeamId не должны повторяться.");
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var game = await LockGame(request.GameId, default) ?? throw Missing("Игра");
        if (game.Status != GameStatus.Published) throw Conflict("Наборы создаются только для опубликованной игры.");
        if (await db.FormSets.AnyAsync(x => x.GameId == request.GameId))
            throw Conflict("Для игры уже созданы наборы. Список команд фиксируется одной генерацией.");
        // Под той же блокировкой игры и в той же транзакции: после генерации задачи уже нельзя
        // добавить/опубликовать, а в комплект допускаются только опубликованные задачи.
        if (!await db.Tasks.AnyAsync(x => x.GameId == request.GameId && x.Status == TaskStatus.Published))
            throw Conflict("Нельзя генерировать комплекты: в игре нет опубликованных задач. Сначала опубликуйте задачу.");
        var sets = teams.Select(x => new FormSet { GameId = request.GameId, TeamId = x }).ToList();
        db.FormSets.AddRange(sets);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return sets;
    }

    public async Task<Form> CreateForm(CreateFormRequest request)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        var task = await LockTask(request.TaskId) ?? throw Missing("Задача");
        var set = await LockFormSet(request.FormSetId) ?? throw Missing("Набор форм");
        if (set.Status != FormSetStatus.Created) throw Conflict("Добавлять формы можно только в новый набор.");
        if (task.GameId != set.GameId) throw Bad("Задача должна принадлежать той же игре, что и набор.");
        if (task.Status != TaskStatus.Published) throw Conflict("Нельзя назначить неопубликованную задачу.");
        if (await db.Forms.AnyAsync(x => x.FormSetId == set.Id && x.TaskId == task.Id))
            throw Conflict("Эта задача уже назначена набору.");
        var form = new Form { FormSetId = set.Id, TaskId = task.Id };
        db.Forms.Add(form);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        InvalidatePrintCache(set.Id);
        return form;
    }

    public async Task DeleteForm(int id)
    {
        // Сначала узнаём набор формы, затем блокируем его строку: удаление сериализуется
        // с добавлением формы и подготовкой комплекта по той же блокировке LockFormSet.
        var formSetId = await db.Forms.AsNoTracking().Where(x => x.Id == id).Select(x => (int?)x.FormSetId).FirstOrDefaultAsync()
            ?? throw Missing("Форма");
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        var set = await LockFormSet(formSetId) ?? throw Missing("Набор форм");
        if (set.Status != FormSetStatus.Created)
            throw Conflict("Удалять формы можно только из нового комплекта.");
        var form = await db.Forms.FindAsync(id) ?? throw Missing("Форма");
        db.Forms.Remove(form);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        InvalidatePrintCache(set.Id);
    }

    public async Task<Form> PrepareForm(int id)
    {
        // Сначала узнаём набор формы, затем берём его строку под блокировку: параллельные
        // переходы (PrepareForm/PrintForm/PrintSet/IssueSet) сериализуются на комплекте, и
        // форма не может вернуться на более ранний статус.
        var formSetId = await db.Forms.AsNoTracking().Where(x => x.Id == id).Select(x => (int?)x.FormSetId).FirstOrDefaultAsync()
            ?? throw Missing("Форма");
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        var set = await LockFormSet(formSetId) ?? throw Missing("Набор форм");
        var form = await db.Forms.FindAsync(id) ?? throw Missing("Форма");
        if (form.Status != FormStatus.Created || set.Status != FormSetStatus.Created)
            throw Conflict("Подготовить можно только новую форму в новом наборе.");
        form.Status = FormStatus.Prepared;
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        InvalidatePrintCache(set.Id);
        return form;
    }

    public async Task<Form> PrintForm(int id)
    {
        var formSetId = await db.Forms.AsNoTracking().Where(x => x.Id == id).Select(x => (int?)x.FormSetId).FirstOrDefaultAsync()
            ?? throw Missing("Форма");
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        var set = await LockFormSet(formSetId) ?? throw Missing("Набор форм");
        var form = await db.Forms.FindAsync(id) ?? throw Missing("Форма");
        if (form.Status != FormStatus.Prepared || set.Status != FormSetStatus.Prepared)
            throw Conflict("Перед печатью подготовьте форму и набор.");
        form.Status = FormStatus.Printed;
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        InvalidatePrintCache(set.Id);
        return form;
    }

    public async Task<FormSet> PrepareSet(int id)
    {
        // Формы читаются после блокировки комплекта, поэтому параллельно добавленная форма
        // либо уже видна и будет подготовлена, либо CreateForm увидит статус Prepared и откажет.
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        var set = await LockFormSet(id) ?? throw Missing("Набор форм");
        if (set.Status != FormSetStatus.Created) throw Conflict("Подготовить можно только новый набор.");
        var forms = await db.Forms.Where(x => x.FormSetId == id).ToListAsync();
        if (forms.Count == 0) throw Conflict("Сначала добавьте хотя бы одну форму с задачей.");
        foreach (var form in forms) form.Status = FormStatus.Prepared;
        set.Status = FormSetStatus.Prepared;
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        InvalidatePrintCache(set.Id);
        return set;
    }

    public async Task<FormSet> PrintSet(int id)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        var set = await LockFormSet(id) ?? throw Missing("Набор форм");
        if (set.Status != FormSetStatus.Prepared) throw Conflict("Перед печатью подготовьте набор.");
        var forms = await db.Forms.Where(x => x.FormSetId == id).ToListAsync();
        if (forms.Count == 0 || forms.Any(x => x.Status == FormStatus.Created))
            throw Conflict("Перед печатью все формы должны быть подготовлены.");
        foreach (var form in forms) form.Status = FormStatus.Printed;
        set.Status = FormSetStatus.Printed;
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        InvalidatePrintCache(set.Id);
        return set;
    }

    public async Task<FormSet> IssueSet(int id)
    {
        // ReadCommitted + блокировка строки комплекта: параллельная выдача/печать сериализуются
        // на строке, повторный переход отклоняется проверкой статуса. Serializable здесь давал
        // 40001 (concurrent update) при конкурентной печати, поэтому оставлен ReadCommitted.
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        var set = await LockFormSet(id) ?? throw Missing("Набор форм");
        if (set.Status != FormSetStatus.Printed) throw Conflict("Выдать можно только напечатанный набор; повторная выдача запрещена.");
        var registered = await db.FormSets.CountAsync(x => x.GameId == set.GameId);
        var issued = await db.FormSets.CountAsync(x => x.GameId == set.GameId && x.Status == FormSetStatus.Issued);
        if (issued >= registered) throw Conflict("Число выданных наборов не может превышать число зарегистрированных команд.");
        set.Status = FormSetStatus.Issued;
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        InvalidatePrintCache(set.Id);
        return set;
    }
}

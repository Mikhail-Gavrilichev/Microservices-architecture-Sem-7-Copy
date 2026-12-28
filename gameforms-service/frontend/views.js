function optionGames(games) { return '<option value="">Выберите игру</option>' + games.map(g => `<option value="${g.id}">${escapeHtml(g.name)}</option>`).join(''); }
function render() {
  const games = availableGames();
  const gamePageCount = Math.max(1, Math.ceil(state.gameTotal / state.gamePageSize));
  $('#gamesCount').textContent = state.gameTotal; $('#tasksCount').textContent = state.taskTotal; $('#setsCount').textContent = state.setTotal;
  $('#statGames').textContent = state.gameTotal; $('#statPublished').textContent = state.publishedGameCount; $('#statTasks').textContent = state.publishedTaskTotal;
  $('#gamesTotal').textContent = `${state.gameTotal} записей`;
  $('#gamesList').innerHTML = state.games.length ? state.games.map(gameCard).join('') : empty('Пока нет игр', 'Создайте первую игру, чтобы начать подготовку.');
  $('#gamePageInfo').textContent = state.gameTotal ? `Страница ${state.gamePage} из ${gamePageCount} · ${state.gameTotal} игр` : '0 игр';
  $('#gamePrev').disabled = state.gamePage <= 1 || state.gameTotal === 0;
  $('#gameNext').disabled = state.gamePage >= gamePageCount || state.gameTotal === 0;

  const filter = $('#taskFilter');
  filter.innerHTML = '<option value="">Все игры</option>' + games.map(g => `<option value="${g.id}">${escapeHtml(g.name)}</option>`).join('');
  filter.value = state.taskGameId == null ? '' : String(state.taskGameId);
  const filtered = state.tasks.filter(t => state.taskGameId == null || String(t.gameId) === String(state.taskGameId));
  $('#tasksTotal').textContent = `${filtered.length} задач`;
  $('#tasksList').innerHTML = filtered.length ? filtered.map(taskCard).join('') : empty('Задач пока нет', 'Создайте задачу и заполните условие и ответ.');
  const setFilter = $('#setGameFilter');
  setFilter.innerHTML = optionGames(games.filter(game => game.status === 'Published'));
  setFilter.value = state.setGameId == null ? '' : String(state.setGameId);
  $('#setsList').innerHTML = state.sets.length ? state.sets.map(setCard).join('') : empty(
    state.setGameId == null ? 'Выберите опубликованную игру' : 'Комплектов на этой странице нет',
    state.setGameId == null ? 'Сначала опубликуйте игру, чтобы создать комплекты.' : 'Опубликуйте игру и создайте комплекты для команд.');
  const setPageCount = Math.max(1, Math.ceil(state.setTotal / state.setPageSize));
  $('#setPageInfo').textContent = state.setTotal ? `Страница ${state.setPage} из ${setPageCount} · ${state.setTotal} комплектов` : '0 комплектов';
  $('#setPrev').disabled = state.setPage <= 1 || state.setTotal === 0;
  $('#setNext').disabled = state.setPage >= setPageCount || state.setTotal === 0;
  $('#taskForm').elements.gameId.innerHTML = optionGames(games);
  $('#setsForm').elements.gameId.innerHTML = optionGames(games.filter(g => g.status === 'Published'));
}
function empty(title, subtitle) { return `<div class="empty"><div style="font-size:27px">▦</div><strong>${title}</strong><span>${subtitle}</span></div>`; }
function gameCard(g) {
  const open = state.selectedGame === g.id;
  const count = Number(g.taskCount ?? state.tasks.filter(t => t.gameId === g.id).length);
  return `<article class="card"><div class="card-top"><div><h3 class="card-title">${escapeHtml(g.name)}</h3><p class="card-sub">Игра #${g.id} · ${count} задач · ${new Date(g.createdAt).toLocaleDateString('ru-RU')}</p></div>${badge(g.status)}</div>
    ${g.description ? `<p class="card-body">${escapeHtml(g.description)}</p>` : ''}
    ${open ? `<div class="card-body"><strong>Правила игры</strong><br>${escapeHtml(g.rules || 'Не заполнены')}<br><br><strong>Правила формы</strong><br>${escapeHtml(g.formRules || 'Не заполнены')}</div>` : ''}
    <div class="card-actions"><button class="mini" data-action="show-game" data-id="${g.id}">${open ? 'Скрыть детали' : 'Правила и детали'}</button>${g.status === 'Draft' ? `<button class="mini" data-action="rules" data-id="${g.id}">Правила игры</button><button class="mini" data-action="form-rules" data-id="${g.id}">Правила формы</button><button class="mini accent" data-action="publish-game" data-id="${g.id}">Опубликовать →</button>` : ''}<button class="mini" data-action="tasks-game" data-id="${g.id}">Задачи игры</button></div></article>`;
}
function taskCard(t) {
  const game = availableGames().find(g => g.id === t.gameId);
  const open = state.selectedTask === t.id;
  return `<article class="card"><div class="card-top"><div><h3 class="card-title">${escapeHtml(t.title)}</h3><p class="card-sub">${escapeHtml(game?.name || `Игра #${t.gameId}`)} · Задача #${t.id} · ${t.points} балл.</p></div>${badge(t.status)}</div>
    <p class="card-body">${escapeHtml(t.condition || 'Условие пока не заполнено.')}</p>
    ${open ? `<div class="hint" style="margin:16px 0 0"><strong>Правильный ответ:</strong> ${escapeHtml(t.correctAnswer || 'Не указан')}</div>` : ''}
    <div class="card-actions"><button class="mini" data-action="show-task" data-id="${t.id}">${open ? 'Скрыть ответ' : 'Просмотр и ответ'}</button>${t.status === 'Draft' ? `<button class="mini" data-action="edit-task" data-id="${t.id}">Редактировать</button><button class="mini accent" data-action="publish-task" data-id="${t.id}">Опубликовать →</button>` : `<button class="mini warn" data-action="unpublish-task" data-id="${t.id}">Снять публикацию</button>`}</div></article>`;
}
function setCard(s) {
  const detail = state.details[s.id] || { forms: [] }; const forms = detail.forms || [];
  const game = availableGames().find(g => g.id === s.gameId);
  const assigned = new Set(forms.map(f => f.taskId));
  const available = state.tasks.filter(t => t.gameId === s.gameId && t.status === 'Published' && !assigned.has(t.id));
  return `<article class="card" data-set-id="${s.id}"><div class="card-top"><div><h3 class="card-title">Команда ${escapeHtml(s.teamId)}</h3><p class="card-sub">${escapeHtml(game?.name || `Игра #${s.gameId}`)} · Комплект #${s.id} · ${forms.length} форм</p></div>${badge(s.status)}</div>
    ${forms.length ? forms.map(f => `<div class="form-row" data-form-id="${f.id}"><div class="form-left"><strong>Форма #${f.id}</strong><span class="muted">${escapeHtml(f.taskTitle)} · задача #${f.taskId}</span>${badge(f.status)}</div><div class="form-controls">${s.status === 'Created' ? `<button class="mini warn" data-action="delete-form" data-id="${f.id}">Удалить форму</button>` : ''}${f.status === 'Created' && s.status === 'Created' ? `<button type="button" class="mini" data-action="prepare-form" data-id="${f.id}">Подготовить</button>` : ''}${f.status === 'Prepared' && s.status === 'Prepared' ? `<button class="mini" data-action="print-form" data-id="${f.id}">Печать</button>` : ''}</div></div>`).join('') : '<p class="card-body">Формы не добавлены. Назначьте опубликованную задачу ниже.</p>'}
    ${s.status === 'Created' ? `<div class="add-form"><select class="form-task-select" data-set="${s.id}" aria-label="Задача для набора ${s.id}"><option value="">Выберите задачу</option>${available.map(t => `<option value="${t.id}">${escapeHtml(t.title)}</option>`).join('')}</select><button class="mini" data-action="add-form" data-id="${s.id}" ${available.length ? '' : 'disabled'}>＋ Добавить форму</button></div>` : ''}
    <div class="card-actions">${s.status === 'Created' ? `<button class="mini accent" data-action="prepare-set" data-id="${s.id}">Подготовить комплект</button>` : ''}${s.status === 'Prepared' ? `<button class="mini accent" data-action="print-set" data-id="${s.id}">Напечатать комплект</button>` : ''}${s.status === 'Printed' ? `<button class="mini accent" data-action="issue-set" data-id="${s.id}">Выдать команде →</button>` : ''}${['Printed', 'Issued'].includes(s.status) ? `<button class="mini" data-action="print-view" data-id="${s.id}">Лист для печати ↗</button>` : ''}</div></article>`;
}
function switchTab(tab, loadData = true) {
  state.tab = tab;
  ++taskLoadSequence;
  ++setLoadSequence;
  document.querySelectorAll('.page').forEach(p => p.classList.toggle('active', p.id === `${tab}Page`));
  document.querySelectorAll('.nav-item').forEach(n => n.classList.toggle('active', n.dataset.tab === tab));
  $('#breadcrumb').textContent = ({ games: 'Игры', tasks: 'Задачи', sets: 'Комплекты форм' })[tab];
  if (!loadData) return;
  if (tab === 'tasks') loadTasks(state.taskGameId).catch(error => toast('Не удалось загрузить задачи: ' + error.message, true));
  else if (tab === 'sets') {
    if (state.setGameId == null) { state.tasks = []; render(); }
    else loadTasks(state.setGameId).catch(error => toast('Не удалось загрузить задачи: ' + error.message, true));
  } else { state.tasks = []; render(); }
}
async function printView(id) {
  const popup = window.open('', '_blank');
  if (!popup) { toast('Разрешите всплывающие окна для печати.', true); return; }
  try {
    const { data, cacheStatus } = await apiRaw(`/formsets/${id}/print`);
    const forms = Array.isArray(data.forms) ? data.forms : [];
    const rows = forms.map((form, index) => `<section style="padding:24px 0;border-bottom:1px solid #bbb;break-inside:avoid"><h2>Форма #${escapeHtml(form.formId)} · ${index + 1}. ${escapeHtml(form.taskTitle)} <small style="font-weight:normal">(${escapeHtml(form.points)} балл.)</small></h2><p style="white-space:pre-wrap">${escapeHtml(form.condition || '')}</p><div style="margin-top:42px">Ответ: _________________________________________________________</div></section>`).join('');
    const html = `<!doctype html><html lang="ru"><head><meta charset="utf-8"><title>Формы — комплект #${escapeHtml(data.setId ?? id)}</title></head><body style="font-family:Arial,sans-serif;max-width:800px;margin:40px auto;padding:20px;color:#222"><h1>${escapeHtml(data.gameName || 'Игра')}</h1><p>Комплект #${escapeHtml(data.setId ?? id)} · команда ${escapeHtml(data.teamId || '')}</p><p>${escapeHtml(data.rules || '')}</p><p><strong>Правила формы:</strong> ${escapeHtml(data.formRules || '')}</p>${rows}</body></html>`;
    popup.document.write(html);
    popup.document.close();
    popup.focus(); popup.print();
    toast(cacheStatus === 'HIT' ? 'Лист печати открыт из кэша.' : 'Лист печати сформирован.');
  } catch (error) {
    try { if (popup && typeof popup.close === 'function') popup.close(); } catch { /* окно уже закрыто */ }
    toast('Не удалось подготовить лист печати: ' + error.message, true);
  }
}
// Статусные операции не должны очищать списки и заново загружать весь dashboard.
function preserveScroll(callback) {
  const left = window.scrollX || 0;
  const top = window.scrollY || 0;
  callback();
  if (typeof window.scrollTo === 'function') window.scrollTo(left, top);
}
function renderPreservingScroll() { preserveScroll(render); }

function updateFormRow(form, button) {
  const row = button?.closest?.('.form-row');
  if (!row) { renderPreservingScroll(); return; }
  preserveScroll(() => {
    const statusBadge = row.querySelector('.badge');
    if (statusBadge) statusBadge.outerHTML = badge(form.status);
    if (form.status !== 'Created') {
      const prepareButton = row.querySelector('[data-action="prepare-form"]');
      if (prepareButton && typeof prepareButton.remove === 'function') prepareButton.remove();
    }
    if (form.status !== 'Prepared') {
      const printButton = row.querySelector('[data-action="print-form"]');
      if (printButton && typeof printButton.remove === 'function') printButton.remove();
    }
  });
}

function updateSetCard(set, button) {
  const card = button?.closest?.(`article[data-set-id="${set.id}"]`);
  if (!card) { renderPreservingScroll(); return; }
  preserveScroll(() => { card.outerHTML = setCard(set); });
}

async function run(action, id, button) {
  if (action === 'show-game') { state.selectedGame = state.selectedGame === id ? null : id; render(); return; }
  if (action === 'show-task') { state.selectedTask = state.selectedTask === id ? null : id; render(); return; }
  if (action === 'tasks-game') { state.taskGameId = id; switchTab('tasks'); return; }
  if (action === 'print-view') { await printView(id); return; }
  if (action === 'rules' || action === 'form-rules') {
    const game = availableGames().find(g => g.id === id);
    state.textEdit = { id, kind: action }; $('#textDialogTitle').textContent = action === 'rules' ? 'Правила игры' : 'Правила формы';
    $('#textForm').elements.value.value = action === 'rules' ? game.rules : game.formRules;
    $('#textDialog').showModal(); return;
  }
  if (action === 'edit-task') {
    const task = state.tasks.find(t => t.id === id); const form = $('#taskForm'); form.reset();
    form.elements.id.value = id; form.elements.gameId.value = task.gameId; form.elements.gameId.disabled = true;
    form.elements.title.value = task.title; form.elements.condition.value = task.condition; form.elements.correctAnswer.value = task.correctAnswer; form.elements.points.value = task.points;
    $('#taskDialogTitle').textContent = 'Редактировать задачу'; $('#taskDialogEyebrow').textContent = `ЗАДАЧА #${id}`; $('#taskDialog').showModal(); return;
  }
  const routes = {
    'publish-game': `/games/${id}/publish`, 'publish-task': `/tasks/${id}/publish`, 'unpublish-task': `/tasks/${id}/unpublish`,
    'prepare-form': `/forms/${id}/prepare`, 'print-form': `/forms/${id}/print`,
    'prepare-set': `/formsets/${id}/prepare`, 'print-set': `/formsets/${id}/print`, 'issue-set': `/formsets/${id}/issue`
  };
  let affectedSetId = null;
  let updated = null;
  if (action === 'add-form') {
    const select = document.querySelector(`.form-task-select[data-set="${id}"]`);
    if (!select?.value) throw new Error('Выберите задачу для формы.');
    await api('/forms', 'POST', { formSetId: id, taskId: Number(select.value) });
    affectedSetId = id;
  } else if (action === 'delete-form') {
    const form = Object.values(state.details).flatMap(detail => detail.forms || []).find(item => item.id === id);
    if (!form) throw new Error('Форма больше не отображается. Обновите страницу.');
    await api(`/forms/${id}`, 'DELETE');
    affectedSetId = form.formSetId;
  } else if (routes[action]) {
    updated = await api(routes[action], 'POST');
    if (action.endsWith('-set')) affectedSetId = id;
    else if (action === 'prepare-form' || action === 'print-form') {
      const form = Object.values(state.details).flatMap(detail => detail.forms || []).find(item => item.id === id);
      affectedSetId = form?.formSetId ?? null;
    }
  } else return;

  // Ответы статусных маршрутов содержат новый status. Применяем его к
  // затронутому комплекту/форме, не очищая state.sets и не сбрасывая фильтры.
  if (updated && ['prepare-form', 'print-form', 'prepare-set', 'print-set', 'issue-set'].includes(action)) {
    let updatedLocally = false;
    if (action.endsWith('-form')) {
      const form = Object.values(state.details).flatMap(detail => detail.forms || []).find(item => item.id === id);
      if (form) {
        Object.assign(form, updated);
        updateFormRow(form, button);
        updatedLocally = true;
      }
    } else {
      const set = state.sets.find(item => item.id === id);
      if (set) {
        Object.assign(set, updated);
        const forms = state.details[id]?.forms || [];
        if (action === 'prepare-set') forms.forEach(form => { form.status = 'Prepared'; });
        if (action === 'print-set') forms.forEach(form => { form.status = 'Printed'; });
        updateSetCard(set, button);
        updatedLocally = true;
      }
    }
    if (updatedLocally) {
      toast(action === 'prepare-form' ? 'Форма подготовлена.' : 'Готово! Изменения сохранены.');
      return;
    }
  }

  // Добавление/удаление формы и остальные операции по-прежнему обновляются
  // через существующий refresh; для них нужны новые данные о составе набора.
  toast('Готово! Изменения сохранены.'); await refresh(affectedSetId);
}

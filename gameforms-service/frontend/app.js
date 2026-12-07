const state = {
  games: [], gameOptions: [], gameOptionsLoaded: false, gamePage: 1, gamePageSize: 20,
  gameTotal: 0, publishedGameCount: 0, taskTotal: 0, publishedTaskTotal: 0,
  tasks: [], sets: [], details: {}, loadedFormSets: new Set(),
  setGameId: null, taskGameId: null, taskGameInitialized: false, setPage: 1, setPageSize: 20, setTotal: 0,
  tab: 'games', selectedGame: null, selectedTask: null, textEdit: null,
};
const $ = (selector) => document.querySelector(selector);
const escapeHtml = (value) => String(value ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]);
const statusNames = { Draft: 'Черновик', Published: 'Опубликовано', Created: 'Создан', Prepared: 'Подготовлен', Printed: 'Напечатан', Issued: 'Выдан' };
const badge = (status) => `<span class="badge ${escapeHtml(status)}">${statusNames[status] || escapeHtml(status)}</span>`;
let toastTimer;
function toast(message, error = false) {
  const node = $('#toast'); node.textContent = message; node.className = (error ? 'error ' : '') + 'visible';
  clearTimeout(toastTimer); toastTimer = setTimeout(() => node.className = '', 4000);
}
let organizerApiKey = sessionStorage.getItem('gameforms.organizerApiKey') || '';
let organizerKeyPrompt = null;
let refreshSequence = 0;
let gameLoadSequence = 0;
let taskLoadSequence = 0;
let setLoadSequence = 0;

async function api(path, method = 'GET', body, retriedAuth = false) {
  const headers = body === undefined ? {} : { 'Content-Type': 'application/json' };
  if (organizerApiKey) headers['X-Organizer-Key'] = organizerApiKey;
  const response = await fetch('/api' + path, {
    method, headers, body: body === undefined ? undefined : JSON.stringify(body),
  });
  if (response.status === 401 && !retriedAuth) {
    if (!organizerKeyPrompt) organizerKeyPrompt = Promise.resolve(window.prompt('Введите ключ организатора для доступа к задачам.'));
    const key = organizerApiKey || await organizerKeyPrompt;
    organizerKeyPrompt = null;
    if (key) {
      organizerApiKey = key;
      sessionStorage.setItem('gameforms.organizerApiKey', key);
      return api(path, method, body, true);
    }
  }
  if (response.status === 401 && retriedAuth) {
    organizerApiKey = '';
    sessionStorage.removeItem('gameforms.organizerApiKey');
  }
  let data; try { data = await response.json(); } catch { data = null; }
  if (!response.ok) {
    const validation = data?.errors ? Object.values(data.errors).flat().join(' ') : '';
    throw new Error(data?.error || validation || data?.title || `Ошибка HTTP ${response.status}`);
  }
  return data;
}

function mergeGameOptions(games) {
  const byId = new Map(state.gameOptions.map(game => [game.id, game]));
  for (const game of games) byId.set(game.id, { ...byId.get(game.id), ...game });
  state.gameOptions = [...byId.values()].sort((a, b) => b.id - a.id);
}

function availableGames() { return state.gameOptions.length ? state.gameOptions : state.games; }

async function ensureGameOptions() {
  if (state.gameOptionsLoaded) return;
  const games = await api('/games'); // Full metadata is fetched only when a game selector is opened.
  mergeGameOptions(games);
  state.gameOptionsLoaded = true;
  render();
}

async function loadGamesPage(page = state.gamePage) {
  const sequence = ++gameLoadSequence;
  const requestedPage = Math.max(1, page);
  const data = await api(`/games?page=${requestedPage}&pageSize=${state.gamePageSize}`);
  if (sequence !== gameLoadSequence) return;
  const totalCount = data.totalCount || 0;
  const maxPage = Math.max(1, Math.ceil(totalCount / state.gamePageSize));
  if (requestedPage > maxPage) return loadGamesPage(maxPage);
  state.gamePage = data.page || requestedPage;
  state.games = data.items || [];
  state.gameTotal = totalCount;
  state.publishedGameCount = data.publishedGameCount || 0;
  state.taskTotal = data.taskCount || 0;
  state.publishedTaskTotal = data.publishedTaskCount || 0;
  mergeGameOptions(state.games);
  render();
}

async function refresh(invalidateSetId = null) {
  const sequence = ++refreshSequence;
  state.gameOptionsLoaded = false;
  ++taskLoadSequence;
  ++setLoadSequence; // Не даём незавершённым запросам вернуть состояние до refresh.
  if (invalidateSetId !== null) {
    delete state.details[invalidateSetId];
    state.loadedFormSets.delete(invalidateSetId);
  }
  await loadGamesPage(state.gamePage);
  if (sequence !== refreshSequence) return;
  if (state.setGameId == null || !state.gameOptions.some(game => game.id === state.setGameId)) {
    state.setGameId = availableGames().find(game => game.status === 'Published')?.id ?? null;
    state.setPage = 1;
  }
  if (!state.taskGameInitialized) {
    state.taskGameId = state.setGameId ?? availableGames()[0]?.id ?? null;
    state.taskGameInitialized = true;
  } else if (state.taskGameId !== null && !state.gameOptions.some(game => game.id === state.taskGameId)) {
    state.taskGameId = state.setGameId ?? availableGames()[0]?.id ?? null;
  }
  state.tasks = [];
  state.sets = [];
  state.setTotal = 0;
  render();

  if (state.tab === 'tasks') {
    await Promise.all([loadTasks(state.taskGameId), loadSetsPage()]);
  } else if (state.tab === 'sets') await loadSetView();
  else await loadSetsPage();
}

async function loadTasks(gameId) {
  const sequence = ++taskLoadSequence;
  const scope = Number(gameId) || null;
  state.tasks = [];
  render();
  const path = scope === null ? '/tasks' : `/tasks?gameId=${scope}`;
  const tasks = await api(path);
  if (sequence !== taskLoadSequence) return;
  state.tasks = tasks;
  render();
}

async function loadSetView() {
  state.sets = [];
  state.setTotal = 0;
  if (state.setGameId == null) {
    state.tasks = [];
    render();
    return;
  }
  render();
  await loadTasks(state.setGameId);
  await loadSetsPage();
}

async function loadSetsPage() {
  const sequence = ++setLoadSequence;
  const gameId = state.setGameId;
  const page = state.setPage;
  const isCurrent = () => sequence === setLoadSequence && gameId === state.setGameId && page === state.setPage;
  state.sets = [];
  state.setTotal = 0;
  render();
  if (!gameId) return;

  try {
    const pageData = await api(`/formsets?gameId=${gameId}&page=${page}&pageSize=${state.setPageSize}`);
    if (!isCurrent()) return;
    const totalCount = pageData.totalCount;
    const maxPage = Math.max(1, Math.ceil(totalCount / state.setPageSize));
    if (page > maxPage) {
      state.setPage = maxPage;
      return loadSetsPage();
    }
    const sets = pageData.items || [];
    const missingIds = sets.filter(set => !state.loadedFormSets.has(set.id)).map(set => set.id);
    if (missingIds.length) {
      const query = new URLSearchParams();
      missingIds.forEach(id => query.append('formSetIds', id));
      const forms = await api(`/forms?${query.toString()}`);
      if (!isCurrent()) return;
      for (const id of missingIds) {
        state.details[id] = { forms: [] };
        state.loadedFormSets.add(id);
      }
      for (const form of forms) state.details[form.formSetId].forms.push(form);
      for (const id of missingIds) state.details[id].forms.sort((a, b) => a.id - b.id);
    }
    if (!isCurrent()) return;
    state.sets = sets;
    state.setTotal = totalCount;
    render();
  } catch (error) {
    if (isCurrent()) toast('Не удалось загрузить комплекты: ' + error.message, true);
  }
}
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
  return `<article class="card"><div class="card-top"><div><h3 class="card-title">Команда ${escapeHtml(s.teamId)}</h3><p class="card-sub">${escapeHtml(game?.name || `Игра #${s.gameId}`)} · Комплект #${s.id} · ${forms.length} форм</p></div>${badge(s.status)}</div>
    ${forms.length ? forms.map(f => `<div class="form-row"><div class="form-left"><strong>Форма #${f.id}</strong><span class="muted">${escapeHtml(f.taskTitle)} · задача #${f.taskId}</span>${badge(f.status)}</div><div class="form-controls">${s.status === 'Created' ? `<button class="mini warn" data-action="delete-form" data-id="${f.id}">Удалить форму</button>` : ''}${f.status === 'Created' && s.status === 'Created' ? `<button class="mini" data-action="prepare-form" data-id="${f.id}">Подготовить</button>` : ''}${f.status === 'Prepared' && s.status === 'Prepared' ? `<button class="mini" data-action="print-form" data-id="${f.id}">Печать</button>` : ''}</div></div>`).join('') : '<p class="card-body">Формы не добавлены. Назначьте опубликованную задачу ниже.</p>'}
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
function printView(id) {
  const detail = state.details[id];
  const set = state.sets.find(item => item.id === id);
  if (!detail || !set) { toast('Данные комплекта не загружены. Обновите страницу.', true); return; }
  const game = availableGames().find(g => g.id === set.gameId);
  const rows = detail.forms.map((f, index) => {
    const task = state.tasks.find(t => t.id === f.taskId);
    return `<section style="padding:24px 0;border-bottom:1px solid #bbb;break-inside:avoid"><h2>Форма #${f.id} · ${index + 1}. ${escapeHtml(task?.title || f.taskTitle)} <small style="font-weight:normal">(${task?.points ?? 1} балл.)</small></h2><p style="white-space:pre-wrap">${escapeHtml(task?.condition || '')}</p><div style="margin-top:42px">Ответ: _________________________________________________________</div></section>`;
  }).join('');
  const popup = window.open('', '_blank'); if (!popup) { toast('Разрешите всплывающие окна для печати.', true); return; }
  popup.document.write(`<!doctype html><html lang="ru"><head><meta charset="utf-8"><title>Формы — комплект #${id}</title></head><body style="font-family:Arial,sans-serif;max-width:800px;margin:40px auto;padding:20px;color:#222"><h1>${escapeHtml(game?.name || 'Игра')}</h1><p>Комплект #${id}</p><p>${escapeHtml(game?.formRules || '')}</p>${rows}</body></html>`);
  popup.document.close();
  popup.focus(); popup.print();
}
async function run(action, id, button) {
  if (action === 'show-game') { state.selectedGame = state.selectedGame === id ? null : id; render(); return; }
  if (action === 'show-task') { state.selectedTask = state.selectedTask === id ? null : id; render(); return; }
  if (action === 'tasks-game') { state.taskGameId = id; switchTab('tasks'); return; }
  if (action === 'print-view') { printView(id); return; }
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
    await api(routes[action], 'POST');
    if (action.endsWith('-set')) affectedSetId = id;
    else if (action === 'prepare-form' || action === 'print-form') {
      const form = Object.values(state.details).flatMap(detail => detail.forms || []).find(item => item.id === id);
      affectedSetId = form?.formSetId ?? null;
    }
  } else return;
  toast('Готово! Изменения сохранены.'); await refresh(affectedSetId);
}
document.addEventListener('click', async (event) => {
  const nav = event.target.closest('[data-tab]'); if (nav) { switchTab(nav.dataset.tab); return; }
  const open = event.target.closest('[data-open]'); if (open) {
    if (['taskDialog', 'setsDialog'].includes(open.dataset.open)) {
      try { await ensureGameOptions(); } catch (error) { toast('Не удалось загрузить игры: ' + error.message, true); return; }
    }
    if (open.dataset.open === 'taskDialog') { const form = $('#taskForm'); form.reset(); form.elements.id.value = ''; form.elements.gameId.disabled = false; $('#taskDialogTitle').textContent = 'Новая задача'; $('#taskDialogEyebrow').textContent = 'НОВАЯ ЗАПИСЬ'; }
    document.getElementById(open.dataset.open).showModal(); return;
  }
  const close = event.target.closest('[data-close]'); if (close) { close.closest('dialog').close(); return; }
  const action = event.target.closest('[data-action]'); if (!action) return;
  action.disabled = true;
  try { await run(action.dataset.action, Number(action.dataset.id), action); } catch (error) { toast(error.message, true); } finally { action.disabled = false; }
});
$('#gamePrev').addEventListener('click', () => {
  if (state.gamePage > 1) loadGamesPage(state.gamePage - 1).catch(error => toast('Не удалось загрузить игры: ' + error.message, true));
});
$('#gameNext').addEventListener('click', () => {
  const pages = Math.max(1, Math.ceil(state.gameTotal / state.gamePageSize));
  if (state.gamePage < pages) loadGamesPage(state.gamePage + 1).catch(error => toast('Не удалось загрузить игры: ' + error.message, true));
});
const loadGameOptionsOnFocus = () => ensureGameOptions().catch(error => toast('Не удалось загрузить игры: ' + error.message, true));
$('#taskFilter').addEventListener('focus', loadGameOptionsOnFocus);
$('#setGameFilter').addEventListener('focus', loadGameOptionsOnFocus);
$('#taskForm').elements.gameId.addEventListener('focus', loadGameOptionsOnFocus);
$('#setsForm').elements.gameId.addEventListener('focus', loadGameOptionsOnFocus);
$('#taskFilter').addEventListener('change', (event) => {
  state.taskGameId = Number(event.currentTarget.value) || null;
  loadTasks(state.taskGameId).catch(error => toast('Не удалось загрузить задачи: ' + error.message, true));
});
$('#setGameFilter').addEventListener('change', (event) => {
  state.setGameId = Number(event.currentTarget.value) || null;
  state.setPage = 1;
  loadSetView().catch(error => toast('Не удалось загрузить комплекты: ' + error.message, true));
});
$('#setPrev').addEventListener('click', () => {
  if (state.setPage > 1) { state.setPage--; loadSetsPage(); }
});
$('#setNext').addEventListener('click', () => {
  const pages = Math.max(1, Math.ceil(state.setTotal / state.setPageSize));
  if (state.setPage < pages) { state.setPage++; loadSetsPage(); }
});
$('#gameForm').addEventListener('submit', async (event) => {
  event.preventDefault(); const form = event.currentTarget;
  try { await api('/games', 'POST', { name: form.elements.name.value, description: form.elements.description.value }); state.gamePage = 1; form.closest('dialog').close(); form.reset(); toast('Игра создана.'); await refresh(); } catch (error) { toast(error.message, true); }
});
$('#taskForm').addEventListener('submit', async (event) => {
  event.preventDefault(); const form = event.currentTarget; const id = form.elements.id.value;
  const gameId = Number(form.elements.gameId.value);
  try {
    if (id) {
      await api(`/tasks/${id}`, 'PUT', { title: form.elements.title.value, condition: form.elements.condition.value, points: Number(form.elements.points.value) });
      await api(`/tasks/${id}/answer`, 'PUT', { value: form.elements.correctAnswer.value });
    } else {
      await api('/tasks', 'POST', { gameId, title: form.elements.title.value, condition: form.elements.condition.value, correctAnswer: form.elements.correctAnswer.value, points: Number(form.elements.points.value) });
    }
    state.taskGameId = gameId;
    form.closest('dialog').close(); form.reset(); toast(id ? 'Задача обновлена.' : 'Задача создана.'); await refresh();
  } catch (error) { toast(error.message, true); }
});
$('#setsForm').addEventListener('submit', async (event) => {
  event.preventDefault(); const form = event.currentTarget;
  const teamIds = form.elements.teams.value.split(/[,\n;]+/).map(x => x.trim()).filter(Boolean);
  try {
    const gameId = Number(form.elements.gameId.value);
    await api('/formsets/generate', 'POST', { gameId, teamIds });
    state.setGameId = gameId; state.setPage = 1;
    form.closest('dialog').close(); form.reset(); switchTab('sets', false); toast('Комплекты созданы для всех команд.'); await refresh();
  } catch (error) { toast(error.message, true); }
});
$('#textForm').addEventListener('submit', async (event) => {
  event.preventDefault(); const form = event.currentTarget; const { id, kind } = state.textEdit;
  try { await api(`/games/${id}/${kind === 'rules' ? 'rules' : 'form-rules'}`, 'PUT', { value: form.elements.value.value }); form.closest('dialog').close(); toast('Правила сохранены.'); await refresh(); } catch (error) { toast(error.message, true); }
});
refresh().catch(error => toast('Не удалось подключиться к API: ' + error.message, true));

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
let organizerAuthCycle = 0;
let refreshSequence = 0;
let gameLoadSequence = 0;
let taskLoadSequence = 0;
let setLoadSequence = 0;

function clearOrganizerApiKey() {
  organizerApiKey = '';
  sessionStorage.removeItem('gameforms.organizerApiKey');
}

// Ключ нужен только защищённым маршрутам. Публичные списки не должны получать
// секрет просто потому, что он уже сохранён в sessionStorage.
function requiresOrganizerKey(path, method) {
  const route = path.split('?')[0];
  const verb = method.toUpperCase();
  if (route === '/tasks' || route.startsWith('/tasks/')) return true;
  if (route === '/games') return verb === 'POST';
  if (route.startsWith('/games/')) return verb !== 'GET';
  if (route === '/forms') return verb === 'POST';
  if (route.startsWith('/forms/')) return verb !== 'GET';
  if (route === '/formsets/generate') return verb === 'POST';
  if (route.startsWith('/formsets/')) {
    if (verb === 'GET') return /\/print\/?$/.test(route);
    return true;
  }
  return false;
}

// Один диалог на параллельные 401. Промис создаётся до вызова prompt(), поэтому
// все ожидания получают один и тот же результат, а не открывают диалог заново.
function requestOrganizerKey(requestCycle = organizerAuthCycle) {
  if (organizerApiKey) return Promise.resolve(organizerApiKey);
  if (organizerKeyPrompt) return organizerKeyPrompt;
  // Ответ запроса, начатого до завершившегося диалога, не должен
  // открывать следующий диалог. Новый запрос после ошибки может начать следующий цикл.
  if (requestCycle !== organizerAuthCycle) return Promise.resolve('');
  organizerAuthCycle += 1;
  let prompt;
  prompt = (async () => {
    try {
      const key = await Promise.resolve().then(() => window.prompt(
        'Введите ключ организатора для доступа к задачам и комплектам.'));
      if (!key) return '';
      organizerApiKey = key;
      sessionStorage.setItem('gameforms.organizerApiKey', key);
      return key;
    } catch {
      return '';
    } finally {
      if (organizerKeyPrompt === prompt) organizerKeyPrompt = null;
    }
  })();
  organizerKeyPrompt = prompt;
  return prompt;
}

async function apiRaw(path, method = 'GET', body, retriedAuth = false, authCycle = organizerAuthCycle) {
  const protectedRequest = requiresOrganizerKey(path, method);
  const headers = body === undefined ? {} : { 'Content-Type': 'application/json' };
  const usedKey = protectedRequest ? organizerApiKey : '';
  if (usedKey) headers['X-Organizer-Key'] = usedKey;
  const response = await fetch('/api' + path, {
    method, headers, body: body === undefined ? undefined : JSON.stringify(body),
  });
  const authError = protectedRequest && (response.status === 401 || response.status === 403);
  if (authError && !retriedAuth) {
    // Не повторяем запрос с уже отклонённым ключом. Если ключ был заменён
    // параллельным запросом, его не очищаем.
    if (usedKey && organizerApiKey === usedKey) clearOrganizerApiKey();
    const key = await requestOrganizerKey(authCycle);
    if (key) return apiRaw(path, method, body, true, authCycle);
  }
  if (authError && retriedAuth && (!usedKey || organizerApiKey === usedKey)) {
    clearOrganizerApiKey();
  }
  let data; try { data = await response.json(); } catch { data = null; }
  if (!response.ok) {
    const validation = data?.errors ? Object.values(data.errors).flat().join(' ') : '';
    throw new Error(data?.error || validation || data?.title || `Ошибка HTTP ${response.status}`);
  }
  const cacheStatus = response.headers?.get ? response.headers.get('X-Print-Cache') : null;
  return { data, cacheStatus };
}

async function api(path, method = 'GET', body) {
  return (await apiRaw(path, method, body)).data;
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

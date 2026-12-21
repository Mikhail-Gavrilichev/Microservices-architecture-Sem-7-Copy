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

async function apiRaw(path, method = 'GET', body, retriedAuth = false) {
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
      return apiRaw(path, method, body, true);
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

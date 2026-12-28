'use strict';

/* =====================================================================
   Вердикт — рабочее место жюри.
   Одна работа = один экран: ответ участника, эталон, две кнопки.
   Имя и роль — локальный выбор экрана; сервер отдельно проверяет секрет команды, ключ судьи или ключ организатора.
   ===================================================================== */

const $ = (selector, root = document) => root.querySelector(selector);
const $$ = (selector, root = document) => Array.from(root.querySelectorAll(selector));
const esc = (value) => String(value ?? '').replace(/[&<>"']/g, (ch) => (
  { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[ch]));

const LS = {
  user: 'verdict.user',
  lastName: 'verdict.lastName',
  decisions: 'verdict.decisions',
  position: 'verdict.position',
  demo: 'verdict.demoItems',
};

const ROLE_LABEL = {
  participant: 'Участник',
  judge: 'Жюри',
  senior: 'Старшее жюри',
  organizer: 'Организатор',
};

const STATUS_LABEL = {
  Assigned: 'назначена', Accepted: 'принята', Escalated: 'передана старшему',
  Queued: 'в очереди', Completed: 'проверена', Declined: 'отказ',
  Created: 'создано', PhotoAttached: 'фото загружено', PhotoInvalid: 'фото отклонено',
  AcceptedForChecking: 'на проверке',
};

const state = {
  user: null,
  judgeId: null,        // соответствующий член жюри на сервере (для реальных работ)
  judges: [],
  catalog: [],
  submissions: [],
  submissionPage: 1,
  submissionPageSize: 50,
  submissionTotal: 0,
  queue: [],
  results: [],
  resultsPage: 1,
  resultsPageSize: 100,
  resultsTotal: 0,
  resultsSubmissionId: null,
  myChecks: [],
  taskFilter: null,     // фильтр работ жюри по задаче
  queueTaskId: null,    // фильтр очереди организатора (GET /checks/queue?taskId=)
  demo: [],             // 100 тестовых работ (только localStorage)
  decisions: {},        // key работы -> 'ok' | 'bad'
  pool: [],             // работы текущей проверки
  idx: 0,
  finished: false,
  previews: {},         // версия фото (photoPath) -> data URL только что загруженного файла
  pendingPhoto: null,   // data URL выбранного, но ещё не загруженного файла
  pendingFile: null,    // сжатый на устройстве файл для отправки
  photoHistory: {},     // решение -> последние 3 версии фото (только этот браузер)
  photoSelectSeq: 0,
  serverOk: true,       // доступен ли backend (иначе работают только тестовые работы)
  sessionGeneration: 0, // поколение сессии: ответы загрузок применяются только к своей сессии
  assignmentTimerId: null, // интервал обратного отсчёта до автоматического освобождения работы
  assignmentVisibilityBound: false,
  assignmentWarned: {}, // ключ периода (работа+дедлайн) -> предупреждение уже показано один раз
  assignmentRefreshInFlight: {},
  assignmentExtendInFlight: {},
  serverWorkSeq: 0,     // порядковый номер запроса работ: устаревший ответ не воскрешает снятую работу
  lastServerWorkAt: 0,  // время последнего успешного запроса своих работ (троттлинг опроса)
};

/* --------------------------------------------------------------- утилиты */

let toastTimer;
function toast(text, error = false) {
  const node = $('#toast');
  node.textContent = text;
  node.className = 'show' + (error ? ' error' : '');
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => { node.className = ''; }, 4000);
}

const readLS = (key, fallback) => {
  try {
    const raw = localStorage.getItem(key);
    return raw === null ? fallback : JSON.parse(raw);
  } catch { return fallback; }
};
const writeLS = (key, value) => {
  try { localStorage.setItem(key, JSON.stringify(value)); } catch { /* приватный режим */ }
};

let organizerApiKey = sessionStorage.getItem('verdict.organizerApiKey') || '';
let organizerKeyPrompt = null;
let judgeApiKey = sessionStorage.getItem('verdict.judgeApiKey') || '';
let judgeKeyPrompt = null;
let teamApiKey = sessionStorage.getItem('verdict.teamApiKey') || '';
let teamKeyPrompt = null;
const photoObjectUrls = new Map();

// Роли не смешиваются: участник — ключ команды, судья — собственный ключ судьи,
// организатор — ключ организатора. Ключ организатора не используется для входа жюри.
function credentialKind() {
  const role = state.user?.role;
  if (role === 'participant') return 'team';
  if (role === 'organizer') return 'organizer';
  return 'judge';
}

async function authorizedFetch(url, options = {}, retriedAuth = false) {
  const headers = { ...(options.headers || {}) };
  const kind = credentialKind();
  if (kind === 'team' && teamApiKey) headers.Authorization = `Bearer ${teamApiKey}`;
  if (kind === 'organizer' && organizerApiKey) headers['X-Organizer-Key'] = organizerApiKey;
  if (kind === 'judge' && judgeApiKey) headers['X-Judge-Key'] = judgeApiKey;
  const response = await fetch(url, { ...options, headers });
  if (response.status !== 401 || retriedAuth) {
    if (response.status === 401 && retriedAuth) {
      if (kind === 'team') { teamApiKey = ''; sessionStorage.removeItem('verdict.teamApiKey'); }
      if (kind === 'organizer') { organizerApiKey = ''; sessionStorage.removeItem('verdict.organizerApiKey'); }
      if (kind === 'judge') { judgeApiKey = ''; sessionStorage.removeItem('verdict.judgeApiKey'); }
    }
    return response;
  }
  if (kind === 'team') {
    if (!teamKeyPrompt) teamKeyPrompt = Promise.resolve(window.prompt('Введите выданный организатором секретный ключ команды.'));
    const key = await teamKeyPrompt;
    teamKeyPrompt = null;
    if (key) {
      teamApiKey = key;
      sessionStorage.setItem('verdict.teamApiKey', key);
      return authorizedFetch(url, options, true);
    }
    return response;
  }
  if (kind === 'organizer') {
    if (!organizerKeyPrompt) organizerKeyPrompt = Promise.resolve(window.prompt('Введите ключ организатора.'));
    const key = organizerApiKey || await organizerKeyPrompt;
    organizerKeyPrompt = null;
    if (key) {
      organizerApiKey = key;
      sessionStorage.setItem('verdict.organizerApiKey', key);
      return authorizedFetch(url, options, true);
    }
    return response;
  }
  // Жюри: только собственный ключ судьи, сервер сам определяет идентификатор судьи.
  if (!judgeKeyPrompt) judgeKeyPrompt = Promise.resolve(window.prompt('Введите выданный организатором ключ судьи.'));
  const judgeKey = judgeApiKey || await judgeKeyPrompt;
  judgeKeyPrompt = null;
  if (judgeKey) {
    judgeApiKey = judgeKey;
    sessionStorage.setItem('verdict.judgeApiKey', judgeKey);
    return authorizedFetch(url, options, true);
  }
  return response;
}

async function api(path, method = 'GET', body) {
  const isForm = body instanceof FormData;
  const response = await authorizedFetch('/api' + path, {
    method,
    headers: isForm || body === undefined ? {} : { 'Content-Type': 'application/json' },
    body: isForm ? body : body === undefined ? undefined : JSON.stringify(body),
  });
  let data = null;
  try { data = await response.json(); } catch { data = null; }
  if (!response.ok) {
    throw new Error(data?.error
      || (data?.errors ? Object.values(data.errors).flat().join(' ') : '')
      || data?.title || `HTTP ${response.status}`);
  }
  return data;
}

async function protectedPhotoUrl(src) {
  if (/^(data:|blob:)/i.test(src)) return src;
  if (photoObjectUrls.has(src)) return photoObjectUrls.get(src);
  const generation = state.sessionGeneration;
  const response = await authorizedFetch(src);
  if (!response.ok) throw new Error(`HTTP ${response.status}`);
  const objectUrl = URL.createObjectURL(await response.blob());
  // Запоздавший ответ предыдущей сессии не должен попадать в кэш новой сессии.
  if (generation === state.sessionGeneration) photoObjectUrls.set(src, objectUrl);
  else URL.revokeObjectURL(objectUrl);
  return objectUrl;
}

async function setProtectedPhoto(img, src) {
  img.dataset.photoUrl = src;
  const objectUrl = await protectedPhotoUrl(src);
  img.src = objectUrl;
}

/* --------------------------------------------------------------- вход */

/* Полная очистка данных предыдущей сессии: списки, каталог, выбранная работа,
   предпросмотры фото и связанные элементы интерфейса. Ключи сессии чистятся отдельно в logout. */
function clearSessionData() {
  for (const url of photoObjectUrls.values()) URL.revokeObjectURL(url);
  photoObjectUrls.clear();
  state.submissions = [];
  state.submissionPage = 1;
  state.submissionTotal = 0;
  state.catalog = [];
  state.results = [];
  state.resultsPage = 1;
  state.resultsTotal = 0;
  state.resultsSubmissionId = null;
  state.queue = [];
  state.judges = [];
  state.myChecks = [];
  state.pool = [];
  state.allPool = [];
  state.idx = 0;
  state.finished = false;
  state.judgeId = null;
  state.taskFilter = null;
  state.queueTaskId = null;
  state.previews = {};
  state.pendingPhoto = null;
  state.pendingFile = null;
  state.photoHistory = {};
  if (state.assignmentTimerId != null && typeof clearInterval === 'function') {
    clearInterval(state.assignmentTimerId);
  }
  state.assignmentTimerId = null;
  state.assignmentWarned = {};
  state.assignmentRefreshInFlight = {};
  state.assignmentExtendInFlight = {};
  state.serverWorkSeq = (state.serverWorkSeq || 0) + 1;
  state.lastServerWorkAt = 0;
  const assignmentTimer = $('#assignmentTimer');
  if (assignmentTimer) assignmentTimer.hidden = true;
  const assignmentWarning = $('#assignmentWarning');
  if (assignmentWarning) assignmentWarning.hidden = true;
  try { localStorage.removeItem(PHOTO_HISTORY_KEY); } catch { /* хранилище недоступно */ }
  const setHtml = (selector, value) => { const el = $(selector); if (el) el.innerHTML = value; };
  const setText = (selector, value) => { const el = $(selector); if (el) el.textContent = value; };
  setHtml('#subList', '');
  setText('#subCount', '');
  setText('#catalogHint', '');
  setHtml('#resultList', '');
  setText('#resultInfo', '');
  setHtml('#queueList', '');
  setText('#queueInfo', '');
  setHtml('#judgeList', '');
  setText('#judgeInfo', '');
  setHtml('#assignJudge', '');
  const submitForm = $('#submitForm');
  if (submitForm?.elements?.catalog) submitForm.elements.catalog.innerHTML = '';
  if (submitForm?.elements?.teamId) submitForm.elements.teamId.value = '';
}

function startSession(user) {
  // Новая сессия не наследует состояние предыдущей, а её запоздавшие загрузки игнорируются.
  state.sessionGeneration += 1;
  clearSessionData();
  state.user = user;
  writeLS(LS.user, user);
  writeLS(LS.lastName, user.name);
  enterApp();
}

function logout() {
  const previousName = state.user?.name || '';
  state.sessionGeneration += 1;
  teamApiKey = '';
  sessionStorage.removeItem('verdict.teamApiKey');
  organizerApiKey = '';
  sessionStorage.removeItem('verdict.organizerApiKey');
  judgeApiKey = '';
  sessionStorage.removeItem('verdict.judgeApiKey');
  clearSessionData();
  state.user = null;
  localStorage.removeItem(LS.user);
  $('#appView').hidden = true;
  $('#loginView').hidden = false;
  const form = $('#loginForm');
  form.elements.name.value = readLS(LS.lastName, '') || previousName;
  form.elements.name.focus();
}

function enterApp() {
  const user = state.user;
  $('#loginView').hidden = true;
  $('#appView').hidden = false;
  $('#whoText').textContent = `${user.name} · ${ROLE_LABEL[user.role] || user.role}`;
  if (user.role === 'participant') loadParticipant();
  else if (user.role === 'organizer') loadOrganizer();
  else loadCheck();
}

const VIEWS = { check: '#checkView', participant: '#participantView', organizer: '#organizerView' };
function showView(name) {
  Object.entries(VIEWS).forEach(([key, selector]) => { $(selector).hidden = key !== name; });
  $('#progressBox').hidden = name !== 'check';
}

/* =====================================================================
   ЭКРАН ПРОВЕРКИ
   ===================================================================== */

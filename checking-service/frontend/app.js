'use strict';

/* =====================================================================
   Вердикт — рабочее место жюри.
   Одна работа = один экран: ответ участника, эталон, две кнопки.
   Имя и роль — локальный выбор экрана; сервер отдельно проверяет секрет команды или организатора.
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
let teamApiKey = sessionStorage.getItem('verdict.teamApiKey') || '';
let teamKeyPrompt = null;
const photoObjectUrls = new Map();

async function authorizedFetch(url, options = {}, retriedAuth = false) {
  const headers = { ...(options.headers || {}) };
  const participant = state.user?.role === 'participant';
  if (participant && teamApiKey) headers.Authorization = `Bearer ${teamApiKey}`;
  if (!participant && organizerApiKey) headers['X-Organizer-Key'] = organizerApiKey;
  const response = await fetch(url, { ...options, headers });
  if (response.status === 401 && participant && !retriedAuth) {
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
  if (response.status === 401 && !participant && !retriedAuth) {
    if (!organizerKeyPrompt) organizerKeyPrompt = Promise.resolve(window.prompt('Введите ключ организатора для доступа к операциям жюри.'));
    const key = organizerApiKey || await organizerKeyPrompt;
    organizerKeyPrompt = null;
    if (key) {
      organizerApiKey = key;
      sessionStorage.setItem('verdict.organizerApiKey', key);
      return authorizedFetch(url, options, true);
    }
  }
  if (response.status === 401 && participant && retriedAuth) {
    teamApiKey = '';
    sessionStorage.removeItem('verdict.teamApiKey');
  }
  if (response.status === 401 && !participant && retriedAuth) {
    organizerApiKey = '';
    sessionStorage.removeItem('verdict.organizerApiKey');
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
  const response = await authorizedFetch(src);
  if (!response.ok) throw new Error(`HTTP ${response.status}`);
  const objectUrl = URL.createObjectURL(await response.blob());
  photoObjectUrls.set(src, objectUrl);
  return objectUrl;
}

async function setProtectedPhoto(img, src) {
  img.dataset.photoUrl = src;
  const objectUrl = await protectedPhotoUrl(src);
  img.src = objectUrl;
}

/* --------------------------------------------------------------- вход */

function startSession(user) {
  state.user = user;
  writeLS(LS.user, user);
  writeLS(LS.lastName, user.name);
  enterApp();
}

function logout() {
  const previousName = state.user?.name || '';
  teamApiKey = '';
  sessionStorage.removeItem('verdict.teamApiKey');
  for (const url of photoObjectUrls.values()) URL.revokeObjectURL(url);
  photoObjectUrls.clear();
  state.user = null;
  localStorage.removeItem(LS.user);
  state.photoHistory = {};
  try { localStorage.removeItem(PHOTO_HISTORY_KEY); } catch { /* хранилище недоступно */ }
  state.pool = [];
  state.idx = 0;
  state.finished = false;
  state.judgeId = null;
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

'use strict';
/* Сценарий «жюри как такси»: напоминание условия, фильтр задачи, комментарий
   модератора, перепроверка и ручной ввод нечитаемого бланка. */

const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

const frontendDir = path.join(__dirname, '..');
const html = fs.readFileSync(path.join(frontendDir, 'index.html'), 'utf8');
const SOURCE = Array.from(html.matchAll(/<script src="\/([^"]+\.js)" defer><\/script>/g),
  (match) => fs.readFileSync(path.join(frontendDir, match[1]), 'utf8')).join('\n');

class FakeElement {
  constructor(tag = 'div') {
    this.tagName = tag.toUpperCase();
    this.children = [];
    this.listeners = {};
    this.dataset = {};
    this.hidden = false;
    this.disabled = false;
    this.value = '';
    this.checked = false;
    this.className = '';
    this.textContent = '';
    this.files = [];
    this.open = false;
    this._html = '';
    this._sub = new Map();
    this.elements = new Proxy({}, { get: (_, name) => this.child(`[name=${String(name)}]`) });
    this.classList = { add() {}, remove() {}, toggle() {}, contains: () => false };
    this.style = {};
  }
  child(selector) {
    if (!this._sub.has(selector)) this._sub.set(selector, new FakeElement());
    return this._sub.get(selector);
  }
  get innerHTML() { return this._html; }
  set innerHTML(value) { this._html = String(value); this.children = []; }
  replaceChildren(...nodes) { this._html = ''; this.children = nodes; }
  append(...nodes) { this.children.push(...nodes); }
  querySelector(selector) { return this.child(selector); }
  querySelectorAll() { return []; }
  addEventListener(type, fn) { (this.listeners[type] ||= []).push(fn); }
  dispatch(type, extra = {}) {
    const event = { type, target: this, currentTarget: this, preventDefault() {}, ...extra };
    return Promise.all((this.listeners[type] || []).map((fn) => fn(event)));
  }
  reset() {
    for (const el of this._sub.values()) { el.value = ''; el.checked = false; el.files = []; }
  }
  showModal() { this.open = true; }
  close() { this.open = false; }
  focus() {}
  closest() { return null; }
  setAttribute(name, value) { this[name] = value; }
}

function createServer() {
  const server = {
    requests: [],
    async fetch(url, options = {}) {
      const method = options.method || 'GET';
      const body = typeof options.body === 'string' && (options.headers || {})['Content-Type'] === 'application/json'
        ? JSON.parse(options.body) : options.body;
      server.requests.push({ url, method, body, headers: options.headers || {} });
      const reply = (status, data) => ({ ok: status < 400, status, json: async () => data });
      if (method === 'GET' && url === '/api/judges') return reply(200, []);
      if (method === 'GET' && url.startsWith('/api/checks/queue')) return reply(200, []);
      if (method === 'GET' && url.startsWith('/api/results')) {
        return reply(200, { items: [], page: 1, pageSize: 100, totalCount: 0 });
      }
      if (method === 'POST' && url === '/api/checks/recheck-task') {
        return reply(200, { taskId: body.taskId, requeued: 2, checkIds: [11, 12] });
      }
      if (method === 'POST' && /^\/api\/checks\/\d+\/recheck$/.test(url)) {
        return reply(200, { id: 13, status: 'Queued', moderatorComment: body.moderatorComment });
      }
      if (method === 'POST' && url === '/api/manual/submissions') {
        return reply(201, { submission: { id: 15 }, checkId: 16 });
      }
      return reply(404, { error: `unexpected ${method} ${url}` });
    },
  };
  return server;
}

class FakeFormData {
  constructor() { this.entries = []; }
  append(name, value) { this.entries.push([name, value]); }
}

function openTab(server) {
  const registry = new Map();
  const listeners = {};
  const timers = new Map();
  let timerSeq = 0;
  const storage = new Map([['session:verdict.organizerApiKey', 'organizer-test-key']]);
  const document = {
    querySelector(selector) {
      if (!registry.has(selector)) registry.set(selector, new FakeElement());
      return registry.get(selector);
    },
    querySelectorAll: () => [],
    addEventListener(type, fn) { (listeners[type] ||= []).push(fn); },
    createElement: (tag) => new FakeElement(tag),
  };
  const context = {
    document, console,
    localStorage: {
      getItem: (key) => (storage.has(key) ? storage.get(key) : null),
      setItem: (key, value) => storage.set(key, String(value)),
      removeItem: (key) => storage.delete(key),
    },
    sessionStorage: {
      getItem: (key) => (storage.has(`session:${key}`) ? storage.get(`session:${key}`) : null),
      setItem: (key, value) => storage.set(`session:${key}`, String(value)),
      removeItem: (key) => storage.delete(`session:${key}`),
    },
    window: { prompt: () => '' },
    fetch: (url, options) => server.fetch(url, options),
    FormData: FakeFormData,
    URL: { createObjectURL: () => 'blob:test', revokeObjectURL() {} },
    setTimeout: () => 0, clearTimeout: () => {},
    setInterval: (fn, ms) => { const id = ++timerSeq; timers.set(id, { fn, ms }); return id; },
    clearInterval: (id) => { timers.delete(id); },
    encodeURIComponent, URLSearchParams, Number, String, Object, Array, JSON, Math, Date, Promise, Error, Map, Set,
  };
  vm.createContext(context);
  vm.runInContext(SOURCE, context);
  return {
    context,
    listeners,
    timers,
    tickTimers: async () => { for (const { fn } of [...timers.values()]) await fn(); },
    $: (selector) => document.querySelector(selector),
    run: (code) => vm.runInContext(code, context),
  };
}

test('экран проверки показывает условие, попытку, комментарий модератора и ручной ввод', () => {
  const server = createServer();
  const tab = openTab(server);
  tab.run(`state.myChecks = [{
    id: 9, status: 'Assigned', taskId: 5, formId: 101, gameId: 1, gameName: 'Игра',
    taskCondition: 'Назовите столицу Франции', answer: 'Париж', correctAnswer: 'Париж',
    photoUrl: null, attempt: 2, moderatorComment: 'Апелляция команды',
    isManual: true, manualNote: 'Бланк повреждён водой'
  }]; state.demo = []; state.decisions = {}; state.taskFilter = null; rebuildPool(); state.idx = 0; renderCheck();`);
  assert.match(tab.$('#conditionReminder').textContent, /Назовите столицу Франции/);
  assert.match(tab.$('#conditionText').textContent, /Условие задачи: Назовите столицу Франции/);
  assert.equal(tab.$('#moderatorComment').hidden, false);
  assert.match(tab.$('#moderatorComment').textContent, /Апелляция команды/);
  assert.match(tab.$('#moderatorComment').textContent, /Бланк повреждён водой/);
  assert.match(tab.$('#workMeta').textContent, /попытка 2/);
  assert.match(tab.$('#workMeta').textContent, /ручной ввод/);
  assert.match(tab.$('#judgeTaskFilter').innerHTML, /Задача #5/);
});

test('фильтр задачи оставляет только работы выбранной задачи', () => {
  const server = createServer();
  const tab = openTab(server);
  tab.run(`state.myChecks = [
    { id: 9, status: 'Assigned', taskId: 5, formId: 101, gameId: 1, taskCondition: 'У1', answer: 'A', correctAnswer: 'A', photoUrl: null },
    { id: 10, status: 'Assigned', taskId: 6, formId: 102, gameId: 1, taskCondition: 'У2', answer: 'B', correctAnswer: 'B', photoUrl: null }
  ]; state.demo = []; state.decisions = {}; state.taskFilter = null; rebuildPool(); state.idx = 0; renderCheck();`);
  tab.$('#judgeTaskFilter').value = '6';
  return tab.$('#judgeTaskFilter').dispatch('change').then(() => {
    assert.equal(tab.run('state.pool.length'), 1);
    assert.equal(tab.run('state.pool[0].taskId'), 6);
    assert.match(tab.$('#conditionReminder').textContent, /У2/);
    tab.$('#judgeTaskFilter').value = '';
    return tab.$('#judgeTaskFilter').dispatch('change');
  }).then(() => {
    assert.equal(tab.run('state.pool.length'), 2);
  });
});

test('после завершения проверки фильтр задач остаётся доступен, напоминание очищается', () => {
  const server = createServer();
  const tab = openTab(server);
  tab.run(`state.myChecks = [{
    id: 9, status: 'Assigned', taskId: 5, formId: 101, gameId: 1, taskCondition: 'Условие', answer: 'A', correctAnswer: 'A', photoUrl: null
  }]; state.demo = []; state.decisions = {}; state.taskFilter = null; rebuildPool(); state.idx = 0; renderCheck();`);
  tab.run('state.finished = true; renderCheck();');
  assert.equal(tab.$('#checkTools').hidden, false);
  assert.equal(tab.$('#conditionReminder').textContent, '');
  assert.match(tab.$('#judgeTaskFilter').innerHTML, /Задача #5/);
});

test('сброс отсутствующей задачи возвращает полный список работ', () => {
  const server = createServer();
  const tab = openTab(server);
  tab.run(`state.myChecks = [
    { id: 9, status: 'Assigned', taskId: 5, formId: 101, gameId: 1, taskCondition: 'У1', answer: 'A', correctAnswer: 'A', photoUrl: null }
  ]; state.demo = []; state.decisions = {}; state.taskFilter = 77; rebuildPool(); state.idx = 0; renderCheck();`);
  assert.equal(tab.run('state.taskFilter'), null);
  assert.equal(tab.run('state.pool.length'), 1);
  assert.match(tab.$('#judgeTaskFilter').innerHTML, /Задача #5/);
});

test('организатор фильтрует очередь по задаче через /checks/queue?taskId=', async () => {
  const server = createServer();
  const tab = openTab(server);
  await tab.run('loadOrganizer()');
  assert.ok(server.requests.some((r) => r.url === '/api/checks/queue'));
  tab.$('#queueTaskFilter').value = '5';
  await tab.$('#queueTaskFilter').dispatch('change');
  assert.ok(server.requests.some((r) => r.url === '/api/checks/queue?taskId=5'));
});

test('организатор запускает массовую и одиночную перепроверку с комментарием', async () => {
  const server = createServer();
  const tab = openTab(server);
  const form = tab.$('#recheckForm');
  form.elements.taskId.value = '5';
  form.elements.comment.value = 'Опечатка в условии';
  await form.dispatch('submit');
  const bulk = server.requests.find((r) => r.method === 'POST' && r.url === '/api/checks/recheck-task');
  assert.deepEqual(bulk.body, { taskId: 5, moderatorComment: 'Опечатка в условии' });

  const click = tab.listeners.click[0];
  const button = { dataset: { recheck: '9' }, disabled: false, closest: () => null };
  button.closest = (selector) => (selector === '[data-recheck]' ? button : null);
  await click({ target: button });
  const single = server.requests.find((r) => r.method === 'POST' && r.url === '/api/checks/9/recheck');
  assert.deepEqual(single.body, { moderatorComment: 'Опечатка в условии' });
});

test('организатор отправляет ручной ввод нечитаемого бланка multipart-запросом', async () => {
  const server = createServer();
  const tab = openTab(server);
  const form = tab.$('#manualForm');
  form.elements.teamId.value = 'team-1';
  form.elements.gameId.value = '1';
  form.elements.taskId.value = '5';
  form.elements.answer.value = '42';
  form.elements.note.value = 'Бланк повреждён водой';
  const file = { name: 'broken.png', type: 'image/png', size: 100 };
  form.elements.photo.files = [file];
  await form.dispatch('submit');
  const request = server.requests.find((r) => r.method === 'POST' && r.url === '/api/manual/submissions');
  assert.ok(request.body instanceof FakeFormData);
  const entries = Object.fromEntries(request.body.entries);
  assert.equal(entries.teamId, 'team-1');
  assert.equal(entries.gameId, '1');
  assert.equal(entries.taskId, '5');
  assert.equal(entries.answer, '42');
  assert.equal(entries.note, 'Бланк повреждён водой');
  assert.equal(entries.photo, file);
  assert.equal(typeof entries.idempotencyKey, 'string');
  assert.ok(entries.idempotencyKey.length > 0);
});

test('выход очищает данные предыдущей команды и сессии', () => {
  const server = createServer();
  const tab = openTab(server);
  tab.run(`state.user = { name: 'team-1', role: 'participant' };
    state.submissions = [{ id: 1, teamId: 'team-1' }];
    state.catalog = [{ formId: 101, teamId: 'team-1' }];
    state.results = [{ id: 5 }]; state.queue = [{ id: 6 }]; state.judges = [{ id: 7 }];
    state.myChecks = [{ id: 8 }]; state.previews = { 'v1.png': 'data:x' }; state.pendingPhoto = 'data:y'; state.pendingFile = { name: 'f' };
    state.photoHistory = { 1: [{ version: 'v1.png' }] };
    rebuildPool(); logout();`);
  assert.equal(tab.run('state.user'), null);
  assert.equal(tab.run('state.submissions.length'), 0);
  assert.equal(tab.run('state.catalog.length'), 0);
  assert.equal(tab.run('state.results.length'), 0);
  assert.equal(tab.run('state.queue.length'), 0);
  assert.equal(tab.run('state.myChecks.length'), 0);
  assert.equal(tab.run('Object.keys(state.previews).length'), 0);
  assert.equal(tab.run('state.pendingPhoto'), null);
  assert.equal(tab.run('Object.keys(state.photoHistory).length'), 0);
  assert.equal(tab.$('#subList').innerHTML, '');
  assert.equal(tab.run("sessionStorage.getItem('verdict.teamApiKey')"), null);
  assert.equal(tab.run("sessionStorage.getItem('verdict.organizerApiKey')"), null);
  assert.equal(tab.run("sessionStorage.getItem('verdict.judgeApiKey')"), null);
});

function deferredServer() {
  const pending = [];
  const server = {
    fetch(url) {
      return new Promise((resolve) => pending.push({ url, resolve }));
    },
  };
  const reply = (status, body) => ({ ok: status < 400, status, json: async () => body });
  return { server, pending, reply };
}

test('запоздавший ответ предыдущей сессии не обновляет экран новой команды', async () => {
  const { server, pending, reply } = deferredServer();
  const tab = openTab(server);
  tab.run("state.user = { name: 'team-1', role: 'participant' };");
  const staleLoad = tab.run('loadParticipant(1)');
  assert.equal(pending.length, 1);
  tab.run("logout(); state.user = { name: 'team-2', role: 'participant' };");
  const freshLoad = tab.run('loadParticipant(1)');
  assert.equal(pending.length, 2);

  pending[0].resolve(reply(200, { items: [{ id: 99, teamId: 'team-1', formId: 1, taskId: 1, answer: 'old', status: 'Created', photoPath: null }], page: 1, pageSize: 50, totalCount: 1 }));
  await staleLoad;
  assert.equal(tab.run('state.submissions.length'), 0);
  assert.equal(tab.run('state.catalog.length'), 0);

  pending[1].resolve(reply(200, { items: [{ id: 100, teamId: 'team-2', formId: 2, taskId: 1, answer: 'new', status: 'Created', photoPath: null }], page: 1, pageSize: 50, totalCount: 1 }));
  await new Promise((resolve) => setImmediate(resolve));
  assert.equal(pending.length, 3);
  assert.equal(pending[2].url, '/api/catalog/forms');
  pending[2].resolve(reply(200, [{ formId: 2, teamId: 'team-2', gameName: 'G', taskId: 1, condition: 'C' }]));
  await freshLoad;
  assert.equal(tab.run('state.submissions[0].id'), 100);
  assert.equal(tab.run('state.catalog[0].formId'), 2);
  assert.match(tab.$('#subList').innerHTML, /Решение #100/);
});

test('ошибка загрузки после смены сессии не показывает данные предыдущей команды', async () => {
  const { server, pending, reply } = deferredServer();
  const tab = openTab(server);
  tab.run(`state.user = { name: 'team-1', role: 'participant' };
    state.submissions = [{ id: 99, teamId: 'team-1' }]; state.catalog = [{ formId: 101 }];`);
  const staleLoad = tab.run('loadParticipant(1)');
  tab.run("logout(); state.user = { name: 'team-2', role: 'participant' };");
  // После logout состояние уже пусто; ошибка старого запроса не должна ничего вернуть.
  pending[0].resolve(reply(500, { error: 'boom' }));
  await staleLoad;
  assert.equal(tab.run('state.submissions.length'), 0);
  assert.equal(tab.run('state.catalog.length'), 0);
  assert.equal(tab.$('#subList').innerHTML, '');
});

test('работа, снятая с судьи, исчезает из активного пула, завершённая история остаётся', async () => {
  const server = createServer();
  const tab = openTab(server);
  const base = (id) => ({
    id, status: 'Assigned', taskId: 5, formId: 100 + id, gameId: 1,
    taskCondition: 'Условие', answer: 'A', correctAnswer: 'A', photoUrl: null,
  });
  server.fetch = async (url) => {
    const reply = (status, data) => ({ ok: status < 400, status, json: async () => data });
    // Сервер переназначил работу 11 другому судье и завершил работу 9: активна только 10.
    if (url === '/api/judges/5/checks') return reply(200, [base(10)]);
    return reply(404, { error: `unexpected ${url}` });
  };
  tab.run(`state.demo = []; state.decisions = { 'check-9': 'ok' }; state.judgeId = 5;
    state.myChecks = [${JSON.stringify(base(9))}, ${JSON.stringify(base(10))}, ${JSON.stringify(base(11))}];
    rebuildPool();`);
  assert.equal(tab.run('state.pool.map((i) => i.key).join(",")'), 'check-9,check-10,check-11');
  await tab.run('fetchServerWork()');
  // 11 снята с судьи и исчезает; 9 завершена в этом браузере и сохраняется как история.
  assert.equal(tab.run('state.pool.map((i) => i.key).join(",")'), 'check-9,check-10');
  assert.equal(tab.run("state.allPool.some((i) => i.key === 'check-11')"), false);
  assert.equal(tab.run('state.decisions["check-9"]'), 'ok');
});

test('организатор открывает вторую страницу результатов и нажимает перепроверку старого результата', async () => {
  const server = createServer();
  const tab = openTab(server);
  const urls = [];
  const oldest = {
    id: 1, checkRequestId: 501, submissionId: 77, isCorrect: false,
    pointsAwarded: 0, comment: '', isSuperseded: false, createdAt: '2026-01-01T00:00:00Z',
  };
  server.fetch = async (url, options = {}) => {
    urls.push(url);
    const reply = (status, data) => ({ ok: status < 400, status, json: async () => data });
    if (url === '/api/judges') return reply(200, []);
    if (url.startsWith('/api/checks/queue')) return reply(200, []);
    if (url.startsWith('/api/results?')) {
      const page = Number(new URLSearchParams(url.split('?')[1]).get('page') || 1);
      return reply(200, page === 1
        ? { items: [], page: 1, pageSize: 100, totalCount: 101 }
        : { items: [oldest], page: 2, pageSize: 100, totalCount: 101 });
    }
    if (url === '/api/checks/501/recheck') return reply(200, { id: 502, status: 'Queued' });
    if (url.startsWith('/api/results?') || url === '/api/results') return reply(200, { items: [], page: 1, pageSize: 100, totalCount: 0 });
    return reply(404, { error: `unexpected ${url}` });
  };
  tab.run('state.resultsPageSize = 100;');
  await tab.run('loadOrganizer()');
  assert.ok(urls.some((u) => u === '/api/results?page=1&pageSize=100'));
  assert.equal(tab.$('#resPagination').hidden, false);
  assert.match(tab.$('#resPageInfo').textContent, /Страница 1 из 2/);

  tab.$('#resNext').dispatch('click');
  await new Promise((resolve) => setImmediate(resolve));
  await new Promise((resolve) => setImmediate(resolve));
  assert.ok(urls.some((u) => u === '/api/results?page=2&pageSize=100'));
  assert.match(tab.$('#resultList').innerHTML, /data-recheck="501"/);
  assert.match(tab.$('#resPageInfo').textContent, /Страница 2 из 2/);

  // Поиск по решению уходит на сервер и сбрасывает страницу.
  const searchForm = tab.$('#resultSearchForm');
  searchForm.elements.submissionId.value = '77';
  await searchForm.dispatch('submit');
  assert.ok(urls.some((u) => u.includes('submissionId=77') && u.includes('page=1')));
});

/* ------------------------------------------------------------------ *
   Срок начала проверки: отсчёт, предупреждение, продление, освобождение.
   ------------------------------------------------------------------ */

function assignedCheck(overrides = {}) {
  const now = Date.now();
  return {
    id: 9, status: 'Assigned', judgeId: 5, taskId: 5, formId: 101, gameId: 1, gameName: 'Игра',
    taskCondition: 'Условие', answer: 'A', correctAnswer: 'A', photoUrl: null, attempt: 1,
    assignedAt: new Date(now - 8 * 60 * 1000).toISOString(),
    startDeadlineAt: new Date(now + 9 * 60 * 1000).toISOString(),
    serverNow: new Date(now).toISOString(),
    ...overrides,
  };
}

async function flushAsync() {
  for (let i = 0; i < 5; i += 1) await new Promise((resolve) => setImmediate(resolve));
}

test('назначенная работа показывает оставшееся время; предупреждение — за 2 минуты и один раз на период', () => {
  const tab = openTab(createServer());
  tab.run(`state.judgeId = 5; state.myChecks = [${JSON.stringify(assignedCheck())}];
    state.demo = []; state.decisions = {}; state.taskFilter = null; rebuildPool(); state.idx = 0; renderCheck();`);
  assert.equal(tab.$('#assignmentTimer').hidden, false);
  assert.match(tab.$('#assignmentTimer').textContent, /До автоматического снятия работы осталось/);
  assert.match(tab.$('#assignmentTimer').textContent, /9:0[01]|8:5[89]/);
  assert.equal(tab.$('#assignmentWarning').hidden, true);

  const soon = new Date(Date.now() + 60 * 1000).toISOString();
  tab.run(`state.pool[0].startDeadlineAt = ${JSON.stringify(soon)};
    state.pool[0].check.startDeadlineAt = state.pool[0].startDeadlineAt; updateAssignmentTimer();`);
  assert.equal(tab.$('#assignmentWarning').hidden, false);
  assert.match(tab.$('#assignmentWarningText').textContent, /автоматически снята через (1:0[01]|0:59)/);
  assert.equal(tab.$('#extendAssignmentBtn').disabled, false);

  tab.run('updateAssignmentTimer(); updateAssignmentTimer(); updateAssignmentTimer();');
  // Toast-предупреждение помечается один раз на конкретный дедлайн, хотя баннер виден всё окно.
  assert.equal(tab.run('Object.keys(state.assignmentWarned).length'), 1);
});

test('кнопка «Продлить время» отправляет запрос, обновляет отсчёт и допускает новое предупреждение', async () => {
  const server = createServer();
  const requests = [];
  server.fetch = async (url, options = {}) => {
    const reply = (status, data) => ({ ok: status < 400, status, json: async () => data });
    const body = options.body ? JSON.parse(options.body) : null;
    requests.push({ url, method: options.method || 'GET', body });
    if (url === '/api/checks/9/extend') {
      const now = Date.now();
      return reply(200, assignedCheck({
        assignedAt: new Date(now - 10 * 60 * 1000).toISOString(),
        startDeadlineAt: new Date(now + 10 * 60 * 1000).toISOString(),
        serverNow: new Date(now).toISOString(),
      }));
    }
    return reply(404, { error: `unexpected ${url}` });
  };
  const tab = openTab(server);
  const soon = new Date(Date.now() + 60 * 1000).toISOString();
  tab.run(`state.judgeId = 5; state.myChecks = [${JSON.stringify(assignedCheck({ startDeadlineAt: soon }))}];
    state.demo = []; state.decisions = {}; state.taskFilter = null; rebuildPool(); state.idx = 0; renderCheck();`);
  assert.equal(tab.$('#assignmentWarning').hidden, false);

  await tab.$('#extendAssignmentBtn').dispatch('click');

  const extend = requests.find((r) => r.url === '/api/checks/9/extend');
  assert.ok(extend, 'должен уйти запрос продления');
  assert.deepEqual(extend.body, { judgeId: 5 });
  assert.ok(tab.run('assignmentRemainingMs(state.pool[0])') > 9 * 60 * 1000 - 5000);
  assert.equal(tab.$('#assignmentWarning').hidden, true);
  assert.match(tab.$('#assignmentTimer').textContent, /10:0[01]|9:59/);

  const soonAgain = new Date(Date.now() + 60 * 1000).toISOString();
  tab.run(`state.pool[0].startDeadlineAt = ${JSON.stringify(soonAgain)};
    state.pool[0].check.startDeadlineAt = state.pool[0].startDeadlineAt; updateAssignmentTimer();`);
  assert.equal(tab.$('#assignmentWarning').hidden, false);
  assert.equal(tab.run('Object.keys(state.assignmentWarned).length'), 2);
});

test('истёкший срок: после серверной сверки работа исчезает из активного списка', async () => {
  const server = createServer();
  server.fetch = async (url) => {
    const reply = (status, data) => ({ ok: status < 400, status, json: async () => data });
    if (url === '/api/judges/5/checks') return reply(200, []);
    return reply(404, { error: `unexpected ${url}` });
  };
  const tab = openTab(server);
  tab.run(`state.judgeId = 5; state.myChecks = [${JSON.stringify(assignedCheck())}];
    state.demo = []; state.decisions = {}; state.taskFilter = null; rebuildPool(); state.idx = 0; renderCheck();`);
  const past = new Date(Date.now() - 1000).toISOString();
  tab.run(`state.pool[0].startDeadlineAt = ${JSON.stringify(past)};
    state.pool[0].check.startDeadlineAt = state.pool[0].startDeadlineAt; updateAssignmentTimer();`);
  await flushAsync();
  assert.equal(tab.run("state.allPool.some((i) => i.key === 'check-9')"), false);
  assert.equal(tab.run('state.pool.length'), 0);
  assert.equal(tab.$('#assignmentTimer').hidden, true);
  assert.equal(tab.$('#assignmentWarning').hidden, true);
});

test('устаревший ответ fetchServerWork не воскрешает уже освобождённую работу', async () => {
  const { server, pending, reply } = deferredServer();
  const tab = openTab(server);
  tab.run(`state.judgeId = 5; state.user = { name: 'Анна', role: 'judge' };
    state.myChecks = []; state.allPool = []; state.pool = []; state.demo = []; state.decisions = {};`);
  const first = tab.run('fetchServerWork()');
  const second = tab.run('fetchServerWork()');
  assert.equal(pending.length, 2);
  // Сначала приходит более поздний ответ (работ снята), затем — устаревший с работой.
  pending[1].resolve(reply(200, []));
  await second;
  pending[0].resolve(reply(200, [assignedCheck()]));
  await first;
  assert.equal(tab.run('state.myChecks.length'), 0);
  assert.equal(tab.run("state.allPool.some((i) => i.key === 'check-9')"), false);
});

test('принятая работа имеет дедлайн стадии завершения: отсчёт, предупреждение и кнопка передачи старшему', () => {
  const tab = openTab(createServer());
  const soon = new Date(Date.now() + 60 * 1000).toISOString();
  const acceptedAt = new Date(Date.now() - 9 * 60 * 1000).toISOString();
  tab.run(`state.judgeId = 5; state.myChecks = [${JSON.stringify(assignedCheck({ status: 'Accepted', acceptedAt, startDeadlineAt: soon }))}];
    state.demo = []; state.decisions = {}; state.taskFilter = null; rebuildPool(); state.idx = 0; renderCheck();`);
  assert.notEqual(tab.run('assignmentDeadlineMs(state.pool[0])'), null);
  assert.equal(tab.$('#assignmentTimer').hidden, false);
  assert.match(tab.$('#assignmentTimer').textContent, /принятой работы/);
  assert.equal(tab.$('#assignmentWarning').hidden, false);
  assert.match(tab.$('#assignmentWarningText').textContent, /Принятая работа/);
  assert.equal(tab.$('#escalateBtn').hidden, false);
});

test('fallback без серверного дедлайна берёт длительность стадии из ответа сервера', () => {
  const tab = openTab(createServer());
  const now = Date.now();
  const check = assignedCheck({
    startDeadlineAt: null,
    assignedAt: new Date(now - 4 * 60 * 1000).toISOString(),
    assignmentTimeoutMinutes: 5,
  });
  tab.run(`state.judgeId = 5; state.myChecks = [${JSON.stringify(check)}];
    state.demo = []; state.decisions = {}; state.taskFilter = null; rebuildPool(); state.idx = 0; renderCheck();`);
  const remaining = tab.run('assignmentRemainingMs(state.pool[0])');
  assert.ok(remaining > 50 * 1000 && remaining < 70 * 1000, `осталось ${remaining} мс, ожидалось около 60 с при стадии 5 минут`);
  assert.equal(tab.$('#assignmentWarning').hidden, false);
});

test('серверный дедлайн при возвращении на экран важнее старого assignedAt', () => {
  const tab = openTab(createServer());
  const now = Date.now();
  const check = assignedCheck({
    assignedAt: new Date(now - 60 * 60 * 1000).toISOString(),
    startDeadlineAt: new Date(now + 9 * 60 * 1000).toISOString(),
    serverNow: new Date(now).toISOString(),
  });
  tab.run(`state.judgeId = 5; state.myChecks = [${JSON.stringify(check)}];
    state.demo = []; state.decisions = {}; state.taskFilter = null; rebuildPool(); state.idx = 0; renderCheck();`);
  assert.ok(tab.run('assignmentRemainingMs(state.pool[0])') > 8 * 60 * 1000);
  assert.equal(tab.$('#assignmentWarning').hidden, true);
  assert.equal(tab.run('state.pool.length'), 1);
});

test('неудачное продление после освобождения сервером удаляет работу из списка', async () => {
  const server = createServer();
  server.fetch = async (url, options = {}) => {
    const reply = (status, data) => ({ ok: status < 400, status, json: async () => data });
    if (url === '/api/checks/9/extend') return reply(409, { error: 'Работа уже назначена другому члену жюри.' });
    if (url === '/api/judges/5/checks') return reply(200, []);
    return reply(404, { error: `unexpected ${url}` });
  };
  const tab = openTab(server);
  const soon = new Date(Date.now() + 60 * 1000).toISOString();
  tab.run(`state.judgeId = 5; state.myChecks = [${JSON.stringify(assignedCheck({ startDeadlineAt: soon }))}];
    state.demo = []; state.decisions = {}; state.taskFilter = null; rebuildPool(); state.idx = 0; renderCheck();`);
  await tab.$('#extendAssignmentBtn').dispatch('click');
  assert.equal(tab.run("state.allPool.some((i) => i.key === 'check-9')"), false);
  assert.equal(tab.run('state.pool.length'), 0);
});

test('периодический тик сверяется с сервером и убирает снятую раньше дедлайна работу', async () => {
  const server = createServer();
  server.fetch = async (url) => {
    const reply = (status, data) => ({ ok: status < 400, status, json: async () => data });
    if (url === '/api/judges/5/checks') return reply(200, []);
    return reply(404, { error: `unexpected ${url}` });
  };
  const tab = openTab(server);
  tab.run(`state.judgeId = 5; state.user = { name: 'Анна', role: 'judge' };
    state.myChecks = [${JSON.stringify(assignedCheck())}];
    state.demo = []; state.decisions = {}; state.taskFilter = null; rebuildPool(); state.idx = 0; renderCheck();
    startAssignmentTicker(); state.lastServerWorkAt = 0;`);
  assert.equal(tab.timers.size, 1);
  await tab.tickTimers();
  assert.equal(tab.run("state.allPool.some((i) => i.key === 'check-9')"), false);
  assert.equal(tab.run('state.myChecks.length'), 0);
});

/* ------------------------------------------------------------------ *
 * Назначение судьи: validation и восстановление disabled после запроса.
 * ------------------------------------------------------------------ */

function makeQueueAssignButton() {
  const button = { dataset: { queue: 'assign', id: '9' }, disabled: false };
  button.closest = (selector) => (selector === '[data-queue]' ? button : null);
  return button;
}

test('назначение без выбранного жюри не отправляет запрос и не блокирует кнопку', async () => {
  const server = createServer();
  const tab = openTab(server);
  const button = makeQueueAssignButton();
  tab.$('#assignJudge').value = '';

  await tab.listeners.click[0]({ target: button });

  assert.equal(button.disabled, false);
  assert.equal(server.requests.filter((request) => request.url === '/api/checks/9/assign').length, 0);
  assert.match(tab.$('#toast').textContent, /Сначала выберите жюри/);
});

test('кнопка назначения доступна после API-ошибки и после успешного повтора', async () => {
  const server = createServer();
  const originalFetch = server.fetch;
  let shouldFail = true;
  const reply = (status, data) => ({ ok: status < 400, status, json: async () => data });
  server.fetch = async (url, options = {}) => {
    if (url === '/api/checks/9/assign') {
      server.requests.push({
        url, method: options.method, headers: options.headers || {},
        body: JSON.parse(options.body),
      });
      return shouldFail
        ? reply(500, { error: 'assignment failed' })
        : reply(200, { id: 9, status: 'Assigned' });
    }
    return originalFetch(url, options);
  };
  const tab = openTab(server);
  const button = makeQueueAssignButton();
  const click = tab.listeners.click[0];
  tab.$('#assignJudge').value = '5';

  await click({ target: button });
  assert.equal(button.disabled, false);
  assert.match(tab.$('#toast').textContent, /assignment failed/);

  shouldFail = false;
  await click({ target: button });
  const assignments = server.requests.filter((request) => request.url === '/api/checks/9/assign');
  assert.equal(assignments.length, 2);
  assert.deepEqual(assignments[1].body, { judgeId: 5 });
  assert.equal(button.disabled, false);
  assert.match(tab.$('#toast').textContent, /Готово/);
});

test('повторный клик во время назначения не создаёт второй запрос', async () => {
  const server = createServer();
  const originalFetch = server.fetch;
  let assignmentCalls = 0;
  let resolveAssignment;
  const reply = (status, data) => ({ ok: status < 400, status, json: async () => data });
  server.fetch = async (url, options = {}) => {
    if (url === '/api/checks/9/assign') {
      assignmentCalls += 1;
      server.requests.push({ url, method: options.method, headers: options.headers || {}, body: JSON.parse(options.body) });
      return new Promise((resolve) => {
        resolveAssignment = () => resolve(reply(200, { id: 9, status: 'Assigned' }));
      });
    }
    return originalFetch(url, options);
  };
  const tab = openTab(server);
  const button = makeQueueAssignButton();
  const click = tab.listeners.click[0];
  tab.$('#assignJudge').value = '5';

  const first = click({ target: button });
  const second = click({ target: button });
  assert.equal(assignmentCalls, 1);
  assert.equal(button.disabled, true);
  resolveAssignment();
  await Promise.all([first, second]);
  assert.equal(button.disabled, false);
});

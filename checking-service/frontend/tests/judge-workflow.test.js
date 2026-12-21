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
      if (method === 'GET' && url === '/api/results') return reply(200, []);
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
    encodeURIComponent, Number, String, Object, Array, JSON, Math, Date, Promise, Error, Map, Set,
  };
  vm.createContext(context);
  vm.runInContext(SOURCE, context);
  return {
    context,
    listeners,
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
});

'use strict';
/* Регрессии фото и выхода: реальный app.js выполняется в vm с минимальной имитацией DOM;
   backend имитирует fetch. Запуск: node --test checking-service/frontend/tests/ */

const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

const SOURCE = fs.readFileSync(path.join(__dirname, '..', 'app.js'), 'utf8');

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
  reset() { for (const el of this._sub.values()) el.checked = false; }
  showModal() { this.open = true; }
  close() { this.open = false; }
  focus() {}
  closest() { return null; }
  setAttribute(name, value) { this[name] = value; }
}

/** Имитация сервера «Вердикта»: одно решение, версия фото меняется при каждой загрузке. */
function createServer() {
  const server = {
    sub: { id: 1, teamId: 'team-1', formId: 101, taskId: 5, answer: '42', photoPath: null, status: 'Created' },
    validations: [],
    uploads: 0,
    photoRequests: [],
    async fetch(url, options = {}) {
      const method = options.method || 'GET';
      const reply = (status, body) => ({ ok: status < 400, status, json: async () => body });
      if (method === 'GET' && (/^\/api\/checks\/\d+\/photo$/.test(url) || url.startsWith('/api/submissions/1/photo?version='))) {
        server.photoRequests.push({ url, headers: options.headers || {} });
        if (options.headers?.['X-Organizer-Key'] !== 'organizer-test-key') return reply(401, { error: 'unauthorized' });
        return { ...reply(200, {}), blob: async () => ({ type: 'image/jpeg' }) };
      }
      if (method === 'GET' && url.startsWith('/api/submissions?')) {
        return reply(200, { items: [{ ...server.sub }], page: 1, pageSize: 50, totalCount: 1 });
      }
      if (method === 'GET' && url === '/api/catalog/forms') return reply(200, []);
      if (method === 'POST' && url === '/api/submissions/1/photo') {
        server.upload();
        return reply(200, { ...server.sub });
      }
      if (method === 'POST' && url === '/api/submissions/1/validate-photo') {
        const body = JSON.parse(options.body);
        server.validations.push(body);
        if (body.photoVersion !== server.sub.photoPath) return reply(409, { error: 'Фото уже изменилось.' });
        server.sub.status = 'AcceptedForChecking';
        return reply(200, { ...server.sub });
      }
      return reply(404, { error: `unexpected ${method} ${url}` });
    },
    upload() {               // загрузка новой версии (в том числе из другой вкладки)
      server.uploads += 1;
      server.sub.photoPath = `v${server.uploads}.png`;
      server.sub.status = 'PhotoAttached';
    },
  };
  return server;
}

/** Одна вкладка браузера: отдельный document, localStorage и состояние app.js. */
function openTab(server, organizerKey = '', { prompt = () => null } = {}) {
  const registry = new Map();
  const document = {
    querySelector(selector) {
      if (!registry.has(selector)) registry.set(selector, new FakeElement());
      return registry.get(selector);
    },
    querySelectorAll: () => [],
    addEventListener() {},
    createElement: (tag) => new FakeElement(tag),
  };
  const storage = new Map();
  if (organizerKey) storage.set('session:verdict.organizerApiKey', organizerKey);
  const revokedObjectUrls = [];
  let objectUrlIndex = 0;
  const context = {
    document,
    console,
    window: { prompt },
    localStorage: {
      getItem: (k) => (storage.has(k) ? storage.get(k) : null),
      setItem: (k, v) => storage.set(k, String(v)),
      removeItem: (k) => storage.delete(k),
    },
    sessionStorage: {
      getItem: (k) => (storage.has(`session:${k}`) ? storage.get(`session:${k}`) : null),
      setItem: (k, v) => storage.set(`session:${k}`, String(v)),
      removeItem: (k) => storage.delete(`session:${k}`),
    },
    fetch: (url, options) => server.fetch(url, options),
    URL: {
      createObjectURL: () => `blob:authorized-photo-${++objectUrlIndex}`,
      revokeObjectURL: (url) => revokedObjectUrls.push(url),
    },
    FormData: class { append() {} },
    FileReader: class { readAsDataURL(file) { this.result = `data:image/png;base64,${file.name}`; this.onload(); } },
    setTimeout: () => 0,
    clearTimeout: () => {},
    encodeURIComponent,
    Number, String, Object, Array, JSON, Math, Date, Promise, Error,
  };
  vm.createContext(context);
  vm.runInContext(SOURCE, context);
  const $ = (selector) => document.querySelector(selector);
  return {
    $,
    revokedObjectUrls,
    organizerKey: () => storage.get('session:verdict.organizerApiKey') || null,
    run: (code) => vm.runInContext(code, context),
    loadList: () => vm.runInContext('loadParticipant(1)', context),
    async uploadPhoto(fileName) {
      const form = $('#photoForm');
      vm.runInContext('openPhotoDialog(1)', context);
      form.elements.file.files = [{ name: fileName }];
      await form.elements.file.dispatch('change');
      await form.dispatch('submit');
    },
    async openValidate() {
      vm.runInContext('openValidateDialog(1)', context);
      await new Promise((resolve) => setImmediate(resolve));
    },
    previewImage: () => $('#validatePreview').children.find((n) => n.tagName === 'IMG') || null,
    confirmButton: () => $('#validateForm').querySelector('.btn.primary'),
    submitValidate() {
      const form = $('#validateForm');
      form.elements.readable.checked = true;
      form.elements.visible.checked = true;
      return form.dispatch('submit');
    },
  };
}

const versionOf = (img) => new URL(img.dataset.photoUrl, 'http://test').searchParams.get('version');

test('защищённое фото загружается с ключом через fetch и открывается в увеличении и очереди', async () => {
  const server = createServer();
  const tab = openTab(server, 'organizer-test-key');
  tab.run("renderPhoto({ photoUrl: '/api/checks/9/photo' })");
  await new Promise((resolve) => setImmediate(resolve));

  const wrap = tab.$('#photoWrap');
  const button = wrap.children[0];
  const image = button.children[0];
  assert.equal(server.photoRequests.length, 1);
  assert.equal(server.photoRequests[0].headers['X-Organizer-Key'], 'organizer-test-key');
  assert.match(image.src, /^blob:authorized-photo-/);

  await button.dispatch('click');
  assert.equal(tab.$('#zoomImg').src, image.src);

  const queueMarkup = tab.run("queueItem({ id: 9, taskId: 5, status: 'Queued', answer: 'answer', correctAnswer: '42', photoUrl: '/api/checks/9/photo' })");
  assert.match(queueMarkup, /data-photo-src="\/api\/checks\/9\/photo"/);
  assert.doesNotMatch(queueMarkup, /<img[^>]+\ssrc=/);
});

test('выход очищает ключ и освобождает фото; кэш ограничен', async () => {
  const server = createServer();
  const tab = openTab(server, 'organizer-test-key');
  await tab.run("Promise.all(Array.from({ length: 30 }, (_, i) => protectedPhotoUrl(`/api/checks/${i + 1}/photo`)))");
  assert.equal(tab.run('photoObjectUrls.size'), 24);
  assert.equal(tab.revokedObjectUrls.length, 6);

  tab.run("renderPhoto({ photoUrl: '/api/checks/100/photo' })");
  await new Promise((resolve) => setImmediate(resolve));
  const photoUrl = tab.$('#photoWrap').children[0].children[0].src;
  tab.run('logout()');

  assert.equal(tab.organizerKey(), null);
  assert.equal(tab.run('organizerApiKey'), '');
  assert.equal(tab.run('photoObjectUrls.size'), 0);
  assert.equal(tab.run('evictedPhotoObjectUrls.size'), 0);
  assert.ok(tab.revokedObjectUrls.includes(photoUrl));

  let finishUnauthorizedRequest;
  const pendingServer = createServer();
  pendingServer.fetch = () => new Promise((resolve) => { finishUnauthorizedRequest = resolve; });
  const pendingTab = openTab(pendingServer, 'another-organizer-key');
  const pending = pendingTab.run("authorizedFetch('/api/checks/1/photo')");
  pendingTab.run('logout()');
  finishUnauthorizedRequest({ status: 401, ok: false, json: async () => ({}) });
  await pending;
  assert.equal(pendingTab.organizerKey(), null, 'late 401 must not restore the key after logout');
  assert.equal(pendingTab.run('organizerApiKey'), '');
});

test('выход очищает данные организатора; после отмены ключа они не возвращаются', async () => {
  const server = createServer();
  let promptCount = 0;
  const tab = openTab(server, '', { prompt: () => { promptCount += 1; return null; } });
  tab.run(`
    state.user = { name: 'Старый пользователь', role: 'organizer' };
    state.judges = [{ id: 7, name: 'Старый судья', role: 'Judge', isAvailable: true }];
    state.queue = [{ id: 88, taskId: 6, status: 'Queued', answer: 'СЕКРЕТНЫЙ ОТВЕТ', correctAnswer: 'СЕКРЕТНЫЙ ЭТАЛОН', photoUrl: null }];
    state.results = [{ id: 4, submissionId: 88, isCorrect: true, pointsAwarded: 5, createdAt: '2026-12-06T00:00:00Z' }];
    state.myChecks = [{ id: 88, correctAnswer: 'СЕКРЕТНЫЙ ЭТАЛОН' }];
    renderOrganizer();
  `);
  assert.match(tab.$('#queueList').innerHTML, /СЕКРЕТНЫЙ ОТВЕТ/);
  assert.match(tab.$('#resultList').innerHTML, /Результат #4/);

  tab.run('logout()');
  assert.equal(tab.run('state.queue.length + state.results.length + state.judges.length + state.myChecks.length'), 0);
  assert.equal(tab.$('#judgeInfo').textContent, '');
  assert.equal(tab.$('#judgeList').innerHTML, '');
  assert.equal(tab.$('#queueInfo').textContent, '');
  assert.equal(tab.$('#queueList').innerHTML, '');
  assert.equal(tab.$('#resultInfo').textContent, '');
  assert.equal(tab.$('#resultList').innerHTML, '');
  assert.equal(tab.$('#assignJudge').innerHTML, '');

  server.fetch = async (url) => {
    const body = { error: 'unauthorized' };
    return { ok: false, status: 401, json: async () => body };
  };
  tab.run("startSession({ name: 'Новый пользователь', role: 'organizer' })");
  await new Promise((resolve) => setImmediate(resolve));

  assert.ok(promptCount > 0, 'новому пользователю показан запрос ключа');
  assert.equal(tab.run('state.queue.length + state.results.length + state.judges.length'), 0);
  assert.doesNotMatch(tab.$('#queueList').innerHTML, /СЕКРЕТНЫЙ/);
  assert.doesNotMatch(tab.$('#resultList').innerHTML, /Результат #4/);
});

test('запоздалые успешные ответы организатора после выхода игнорируются', async () => {
  const pendingRequests = [];
  const server = createServer();
  server.fetch = (url) => new Promise((resolve) => pendingRequests.push({ url, resolve }));
  const tab = openTab(server);
  tab.run("state.user = { name: 'Организатор', role: 'organizer' }");
  const loading = tab.run('loadOrganizer()');
  assert.equal(pendingRequests.length, 3);

  tab.run('logout()');
  const payloads = {
    '/api/judges': [{ id: 9, name: 'Запоздалый судья', role: 'Judge', isAvailable: true }],
    '/api/checks/queue': [{ id: 99, taskId: 6, status: 'Queued', answer: 'ЗАПОЗДАЛЫЙ ОТВЕТ', correctAnswer: 'ЗАПОЗДАЛЫЙ ЭТАЛОН', photoUrl: null }],
    '/api/results': [{ id: 10, submissionId: 99, isCorrect: true, pointsAwarded: 5, createdAt: '2026-12-06T00:00:00Z' }],
  };
  for (const request of pendingRequests) {
    request.resolve({ ok: true, status: 200, json: async () => payloads[request.url] });
  }
  await loading;

  assert.equal(tab.run('state.queue.length + state.results.length + state.judges.length'), 0);
  assert.equal(tab.$('#judgeList').innerHTML, '');
  assert.equal(tab.$('#queueList').innerHTML, '');
  assert.equal(tab.$('#resultList').innerHTML, '');
});

test('выход очищает уже показанные ответ, эталон и условие работы жюри', () => {
  const tab = openTab(createServer());
  tab.run(`
    state.user = { name: 'Судья', role: 'judge' };
    state.judgeId = 12;
    state.myChecks = [{ id: 31, answer: 'ОТВЕТ УЧАСТНИКА', correctAnswer: 'ЭТАЛОН', taskCondition: 'УСЛОВИЕ' }];
    state.pool = [{ key: 'check-31', kind: 'server', id: 31, answer: 'ОТВЕТ УЧАСТНИКА', correctAnswer: 'ЭТАЛОН', taskCondition: 'УСЛОВИЕ', photoUrl: null, status: 'Assigned' }];
    renderCheck();
  `);
  assert.equal(tab.$('#answerText').textContent, 'ОТВЕТ УЧАСТНИКА');
  assert.equal(tab.$('#refText').textContent, 'ЭТАЛОН');
  assert.equal(tab.$('#conditionText').textContent, 'Условие: УСЛОВИЕ');

  tab.run('logout()');
  assert.equal(tab.run('state.pool.length + state.myChecks.length + state.queue.length'), 0);
  assert.equal(tab.$('#answerText').textContent, '');
  assert.equal(tab.$('#refText').textContent, '');
  assert.equal(tab.$('#conditionText').textContent, '');
  assert.equal(tab.$('#workMeta').textContent, '');
  assert.equal(tab.$('#photoWrap').innerHTML, '');
  assert.equal(tab.$('#judgeNotice').innerHTML, '');
});

test('loadCheck игнорирует список судей из предыдущей сессии', async () => {
  let finishOldRequest;
  let judgeRequestCount = 0;
  const server = createServer();
  server.fetch = (url) => {
    if (url === '/api/judges') {
      judgeRequestCount += 1;
      if (judgeRequestCount === 1) return new Promise((resolve) => { finishOldRequest = resolve; });
      return Promise.resolve({ ok: true, status: 200, json: async () => [] });
    }
    if (url === '/api/judges/12/checks') return Promise.resolve({ ok: true, status: 200, json: async () => [] });
    throw new Error(`unexpected ${url}`);
  };
  const tab = openTab(server);
  tab.run("state.user = { name: 'Судья', role: 'judge' }");
  const oldLoading = tab.run('loadCheck()');
  tab.run('logout()');
  tab.run("startSession({ name: 'Судья', role: 'judge' })");
  await new Promise((resolve) => setImmediate(resolve));

  finishOldRequest({ ok: true, status: 200, json: async () => [
    { id: 12, name: 'Судья', role: 'Judge', isAvailable: true },
  ] });
  await oldLoading;

  assert.equal(tab.run('state.judges.length + state.myChecks.length + state.queue.length + state.pool.length'), 0);
  assert.equal(tab.run('state.judgeId'), null);
  assert.equal(tab.$('#answerText').textContent, '');
  assert.equal(tab.$('#refText').textContent, '');
});

test('fetchServerWork игнорирует назначение из предыдущей сессии жюри', async () => {
  let finishOldRequest;
  let checkRequestCount = 0;
  const server = createServer();
  server.fetch = (url) => {
    if (url === '/api/judges/12/checks') {
      checkRequestCount += 1;
      if (checkRequestCount === 1) return new Promise((resolve) => { finishOldRequest = resolve; });
      return Promise.resolve({ ok: true, status: 200, json: async () => [] });
    }
    if (url === '/api/judges') return Promise.resolve({ ok: true, status: 200, json: async () => [
      { id: 12, name: 'Судья', role: 'Judge', isAvailable: true },
    ] });
    throw new Error(`unexpected ${url}`);
  };
  const tab = openTab(server);
  tab.run("state.user = { name: 'Судья', role: 'judge' }; state.judgeId = 12");
  const oldLoading = tab.run('fetchServerWork()');
  tab.run('logout()');
  tab.run("startSession({ name: 'Судья', role: 'judge' })");
  await new Promise((resolve) => setImmediate(resolve));

  finishOldRequest({ ok: true, status: 200, json: async () => [
    { id: 31, taskId: 6, answer: 'ЗАПОЗДАЛЫЙ ОТВЕТ', correctAnswer: 'ЗАПОЗДАЛЫЙ ЭТАЛОН', taskCondition: 'УСЛОВИЕ', status: 'Assigned' },
  ] });
  await oldLoading;

  assert.equal(checkRequestCount, 2);
  assert.equal(tab.run('state.myChecks.length + state.queue.length + state.pool.length'), 0);
  assert.equal(tab.run('state.judgeId'), 12, 'новая сессия сохраняет собственный выбор судьи');
  assert.equal(tab.$('#answerText').textContent, '');
  assert.equal(tab.$('#refText').textContent, '');
});

test('две вкладки: диалог показывает и подтверждает одну и ту же версию фото', async () => {
  const server = createServer();
  const tab1 = openTab(server, 'organizer-test-key');
  await tab1.loadList();
  await tab1.uploadPhoto('A');                 // вкладка 1 загрузила фото A (локальный предпросмотр A)
  assert.equal(server.sub.photoPath, 'v1.png');

  server.upload();                             // вкладка 2 заменила фото на B
  await tab1.loadList();                       // вкладка 1 обновила список: текущая версия — B
  await tab1.openValidate();

  const form = tab1.$('#validateForm');
  const img = tab1.previewImage();
  assert.ok(img, 'предпросмотр должен загружаться с сервера, а не из локального кэша');
  assert.equal(versionOf(img), 'v2.png');
  assert.match(img.dataset.photoUrl, /^\/api\/submissions\/1\/photo\?version=/);
  assert.match(img.src, /^blob:authorized-photo-/);
  assert.equal(form.elements.photoVersion.value, versionOf(img));

  // До показа этой версии подтверждение заблокировано и запрос не уходит.
  assert.equal(tab1.confirmButton().disabled, true);
  await tab1.submitValidate();
  assert.equal(server.validations.length, 0);

  await img.dispatch('load');
  assert.equal(tab1.confirmButton().disabled, false);
  await tab1.submitValidate();
  assert.equal(server.validations.length, 1);
  assert.equal(server.validations[0].photoVersion, versionOf(img));
  assert.equal(server.sub.status, 'AcceptedForChecking');
});

test('после перезагрузки страницы диалог загружает предпросмотр текущей версии', async () => {
  const server = createServer();
  const before = openTab(server, 'organizer-test-key');
  await before.loadList();
  await before.uploadPhoto('A');

  const reloaded = openTab(server, 'organizer-test-key'); // перезагрузка: локального кэша предпросмотров нет
  await reloaded.loadList();
  await reloaded.openValidate();
  const img = reloaded.previewImage();
  assert.ok(img, 'после перезагрузки предпросмотр должен быть доступен');
  assert.equal(versionOf(img), 'v1.png');
  assert.equal(reloaded.$('#validateForm').elements.photoVersion.value, 'v1.png');
  assert.equal(reloaded.confirmButton().disabled, true);

  await img.dispatch('load');
  await reloaded.submitValidate();
  assert.deepEqual(server.validations.map((v) => v.photoVersion), ['v1.png']);
});

test('если показать версию не удалось, подтверждение остаётся заблокированным', async () => {
  const server = createServer();
  const tab = openTab(server);
  await tab.loadList();
  await tab.uploadPhoto('A');
  await tab.loadList();
  tab.openValidate();
  const img = tab.previewImage();
  await img.dispatch('error');                 // например, версию уже заменили в другой вкладке
  assert.equal(tab.confirmButton().disabled, true);
  assert.match(tab.$('#validatePreview').innerHTML, /Обновите список/);
  await tab.submitValidate();
  assert.equal(server.validations.length, 0);
});

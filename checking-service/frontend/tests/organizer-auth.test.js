'use strict';

const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

const frontendDir = path.join(__dirname, '..');
const source = ['app.js', 'demo.js', 'participants.js']
  .map((file) => fs.readFileSync(path.join(frontendDir, file), 'utf8')).join('\n');

function reply(status, data) {
  return {
    ok: status >= 200 && status < 300,
    status,
    json: async () => data,
  };
}

function makeHarness(handler, initialKey = '') {
  const storage = new Map();
  if (initialKey) storage.set('session:verdict.organizerApiKey', initialKey);
  const requests = [];
  let promptCount = 0;
  let promptImplementation = () => '';
  const context = {
    console, Promise, URLSearchParams, Map, Set, Object, Array, String, Number, JSON, Math, Date, RegExp,
    FormData: class FakeFormData {},
    localStorage: { getItem: () => null, setItem() {}, removeItem() {} },
    sessionStorage: {
      getItem: (key) => storage.get(`session:${key}`) || null,
      setItem: (key, value) => storage.set(`session:${key}`, String(value)),
      removeItem: (key) => storage.delete(`session:${key}`),
    },
    window: {
      prompt: () => { promptCount += 1; return promptImplementation(); },
    },
    document: {},
    fetch: async (url, options = {}) => {
      const request = {
        url,
        method: options.method || 'GET',
        headers: options.headers || {},
      };
      requests.push(request);
      return handler(request);
    },
  };
  vm.createContext(context);
  vm.runInContext(source, context, { filename: 'verdict-frontend.js' });
  // loadOrganizer's rendering is irrelevant to this auth regression test.
  vm.runInContext(`state.user = { name: 'org', role: 'organizer' };
    showView = () => {};
    updateDemoInfo = () => {};
    renderOrganizer = () => {};
    toast = () => {};`, context);
  return {
    context, requests, storage,
    get promptCount() { return promptCount; },
    setPrompt(implementation) { promptImplementation = implementation; },
  };
}

function organizerResponse(request, expectedKey = 'secret-key') {
  if (request.headers['X-Organizer-Key'] !== expectedKey) {
    return reply(401, { error: 'unauthorized' });
  }
  if (request.url === '/api/judges') return reply(200, []);
  if (request.url.startsWith('/api/checks/queue')) return reply(200, []);
  if (request.url.startsWith('/api/results')) {
    return reply(200, { items: [], page: 1, pageSize: 100, totalCount: 0 });
  }
  return reply(404, { error: 'unexpected' });
}

test('вход организатора с тремя параллельными 401 запрашивает ключ один раз', async () => {
  const harness = makeHarness(organizerResponse);
  harness.setPrompt(() => 'secret-key');

  await vm.runInContext('loadOrganizer()', harness.context);

  assert.equal(harness.promptCount, 1);
  assert.equal(harness.requests.length, 6);
  assert.equal(harness.requests.slice(0, 3).every((request) => !request.headers['X-Organizer-Key']), true);
  assert.equal(harness.requests.slice(3).every((request) => request.headers['X-Organizer-Key'] === 'secret-key'), true);
  assert.equal(harness.storage.get('session:verdict.organizerApiKey'), 'secret-key');

  // Следующее обновление данных использует тот же ключ, без нового диалога.
  await vm.runInContext('loadOrganizer()', harness.context);
  assert.equal(harness.promptCount, 1);
  assert.equal(harness.requests.slice(6).every((request) => request.headers['X-Organizer-Key'] === 'secret-key'), true);
});

test('сохранённый организаторский ключ не запрашивается повторно', async () => {
  const harness = makeHarness((request) => organizerResponse(request, 'saved-key'), 'saved-key');
  harness.setPrompt(() => 'must-not-be-used');

  await vm.runInContext('loadOrganizer()', harness.context);

  assert.equal(harness.promptCount, 0);
  assert.equal(harness.requests.length, 3);
  assert.equal(harness.requests.every((request) => request.headers['X-Organizer-Key'] === 'saved-key'), true);
});

test('403 после повтора очищает ключ и не открывает последовательные диалоги', async () => {
  const harness = makeHarness(() => reply(403, { error: 'forbidden' }));
  harness.setPrompt(() => 'wrong-key');

  await assert.rejects(vm.runInContext("api('/judges')", harness.context), /forbidden/);

  assert.equal(harness.promptCount, 1);
  assert.equal(harness.requests.length, 2);
  assert.equal(harness.storage.has('session:verdict.organizerApiKey'), false);
});

test('запоздавшие 401 после отмены входа не открывают последовательные диалоги', async () => {
  const pending = [];
  const harness = makeHarness(() => new Promise((resolve) => pending.push(resolve)));
  harness.setPrompt(() => '');
  const loading = vm.runInContext('loadOrganizer()', harness.context);
  assert.equal(pending.length, 3);
  const unauthorized = () => reply(401, { error: 'unauthorized' });

  pending[0](unauthorized());
  await new Promise((resolve) => setImmediate(resolve));
  pending[1](unauthorized());
  pending[2](unauthorized());
  await loading;

  assert.equal(harness.promptCount, 1);
  assert.equal(harness.requests.length, 3);
});

'use strict';

const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

const source = fs.readFileSync(path.join(__dirname, '..', 'app.js'), 'utf8');

function reply(status, data) {
  return {
    ok: status >= 200 && status < 300,
    status,
    headers: { get: () => null },
    json: async () => data,
  };
}

function makeHarness(handler, initialKey = '') {
  const storage = new Map();
  if (initialKey) storage.set('gameforms.organizerApiKey', initialKey);
  const requests = [];
  let promptCount = 0;
  let promptImplementation = () => '';
  const context = {
    console, Promise, URLSearchParams, Map, Set, Object, Array, String, Number, JSON, Math, Date, RegExp,
    sessionStorage: {
      getItem: (key) => storage.get(key) || null,
      setItem: (key, value) => storage.set(key, String(value)),
      removeItem: (key) => storage.delete(key),
    },
    window: {
      prompt: () => { promptCount += 1; return promptImplementation(); },
    },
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
  vm.runInContext(source, context, { filename: 'gameforms-app.js' });
  return {
    context, requests, storage,
    get promptCount() { return promptCount; },
    setPrompt(implementation) { promptImplementation = implementation; },
  };
}

test('сохранённый ключ используется для создания комплектов, а публичный GET его не получает', async () => {
  const harness = makeHarness((request) => {
    if (request.url === '/api/formsets/generate') {
      return request.headers['X-Organizer-Key'] === 'saved-key'
        ? reply(201, [{ id: 1 }]) : reply(401, { error: 'unauthorized' });
    }
    if (request.url === '/api/games') return reply(200, []);
    return reply(404, { error: 'unexpected' });
  }, 'saved-key');
  harness.setPrompt(() => 'must-not-be-used');

  await vm.runInContext("api('/formsets/generate', 'POST', { gameId: 2, teamIds: ['team-1'] })", harness.context);
  await vm.runInContext("api('/games')", harness.context);

  assert.equal(harness.promptCount, 0);
  const generate = harness.requests.find((request) => request.url === '/api/formsets/generate');
  const games = harness.requests.find((request) => request.url === '/api/games');
  assert.equal(generate.headers['X-Organizer-Key'], 'saved-key');
  assert.equal(Object.hasOwn(games.headers, 'X-Organizer-Key'), false);
  assert.equal(harness.storage.get('gameforms.organizerApiKey'), 'saved-key');
});

test('три параллельных 401 при создании комплектов открывают один диалог', async () => {
  const harness = makeHarness((request) => {
    return request.headers['X-Organizer-Key'] === 'new-key'
      ? reply(201, [{ id: 1 }]) : reply(401, { error: 'unauthorized' });
  });
  harness.setPrompt(() => 'new-key');

  await vm.runInContext(`Promise.all([
    api('/formsets/generate', 'POST', { gameId: 2, teamIds: ['team-1'] }),
    api('/formsets/generate', 'POST', { gameId: 2, teamIds: ['team-2'] }),
    api('/formsets/generate', 'POST', { gameId: 2, teamIds: ['team-3'] })
  ])`, harness.context);

  assert.equal(harness.promptCount, 1);
  assert.equal(harness.requests.length, 6);
  assert.equal(harness.requests.slice(0, 3).every((request) => !request.headers['X-Organizer-Key']), true);
  assert.equal(harness.requests.slice(3).every((request) => request.headers['X-Organizer-Key'] === 'new-key'), true);
  assert.equal(harness.storage.get('gameforms.organizerApiKey'), 'new-key');
});

test('отклонённый сохранённый ключ заменяется одним новым значением', async () => {
  const harness = makeHarness((request) => {
    return request.headers['X-Organizer-Key'] === 'new-key'
      ? reply(201, [{ id: 1 }]) : reply(401, { error: 'unauthorized' });
  }, 'old-key');
  harness.setPrompt(() => 'new-key');

  await vm.runInContext("api('/formsets/generate', 'POST', { gameId: 2, teamIds: ['team-1'] })", harness.context);

  assert.equal(harness.promptCount, 1);
  assert.deepEqual(harness.requests.map((request) => request.headers['X-Organizer-Key']), ['old-key', 'new-key']);
  assert.equal(harness.storage.get('gameforms.organizerApiKey'), 'new-key');
});

test('403 не запускает бесконечную цепочку повторов и диалогов', async () => {
  const harness = makeHarness(() => reply(403, { error: 'forbidden' }));
  harness.setPrompt(() => 'wrong-key');

  await assert.rejects(
    vm.runInContext("api('/formsets/generate', 'POST', { gameId: 2, teamIds: ['team-1'] })", harness.context),
    /forbidden/,
  );
  assert.equal(harness.promptCount, 1);
  assert.equal(harness.requests.length, 2);
  assert.equal(harness.storage.has('gameforms.organizerApiKey'), false);
});

test('запоздавшие 401 после отмены диалога не открывают новые окна', async () => {
  const pending = [];
  const harness = makeHarness(() => new Promise((resolve) => pending.push(resolve)));
  harness.setPrompt(() => '');
  const calls = [
    vm.runInContext("api('/formsets/generate', 'POST', { gameId: 2, teamIds: ['team-1'] })", harness.context),
    vm.runInContext("api('/formsets/generate', 'POST', { gameId: 2, teamIds: ['team-2'] })", harness.context),
    vm.runInContext("api('/formsets/generate', 'POST', { gameId: 2, teamIds: ['team-3'] })", harness.context),
  ];
  const settled = Promise.allSettled(calls);
  assert.equal(pending.length, 3);
  const unauthorized = () => reply(401, { error: 'unauthorized' });

  pending[0](unauthorized());
  await new Promise((resolve) => setImmediate(resolve));
  pending[1](unauthorized());
  pending[2](unauthorized());
  const results = await settled;

  assert.equal(harness.promptCount, 1);
  assert.equal(harness.requests.length, 3);
  assert.equal(results.every((result) => result.status === 'rejected'), true);
});

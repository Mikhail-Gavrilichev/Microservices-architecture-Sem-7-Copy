const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

const frontendDir = path.resolve(__dirname, '..');
const html = fs.readFileSync(path.join(frontendDir, 'index.html'), 'utf8');
const source = Array.from(html.matchAll(/<script src="\/([^"]+\.js)" defer><\/script>/g),
  match => fs.readFileSync(path.join(frontendDir, match[1]), 'utf8')).join('\n');

function createNode() {
  return {
    innerHTML: '', textContent: '', value: '', disabled: false, className: '', dataset: {},
    elements: { gameId: {
      innerHTML: '', value: '', disabled: false,
      addEventListener(type, listener) { this[`on${type}`] = listener; },
    }, name: { value: '' }, description: { value: '' } },
    classList: { toggle() {} },
    addEventListener(type, listener) { this[`on${type}`] = listener; },
    closest() { return null; },
    showModal() {}, close() {}, reset() {},
  };
}

function makeHarness() {
  const nodes = new Map();
  const node = selector => {
    if (!nodes.has(selector)) nodes.set(selector, createNode());
    return nodes.get(selector);
  };
  const requests = [];
  const listeners = new Map();
  const context = {
    console, URLSearchParams, Date, Map, Set, Promise, Math, Number, String, Object,
    sessionStorage: { getItem() { return null; }, setItem() {}, removeItem() {} },
    document: {
      querySelector: node,
      querySelectorAll() { return [{ classList: { toggle() {} }, dataset: { tab: 'games' } }]; },
      addEventListener(type, listener) { listeners.set(type, listener); }, getElementById: node,
    },
    window: { prompt() { return ''; } },
    setTimeout, clearTimeout,
    fetch: async url => {
      const parsed = new URL(url, 'http://localhost');
      requests.push(parsed.pathname + parsed.search);
      let data;
      if (parsed.pathname === '/api/games') {
        if (!parsed.searchParams.has('page')) {
          data = [
            { id: 1, name: 'Game 1', status: 'Published', taskCount: 2, publishedTaskCount: 1 },
            { id: 2, name: 'Game 2', status: 'Published', taskCount: 3, publishedTaskCount: 2 },
          ];
        } else {
          data = {
            items: [{ id: 2, name: 'Game 2', status: 'Published', taskCount: 3, publishedTaskCount: 2 }],
            page: 1, pageSize: 20, totalCount: 2, publishedGameCount: 2, taskCount: 5,
            publishedTaskCount: 3,
          };
        }
      } else if (parsed.pathname === '/api/formsets') {
        data = { items: [], totalCount: 0, page: 1 };
      } else if (parsed.pathname === '/api/tasks') {
        data = [];
      } else {
        throw new Error(`Unexpected fixture URL: ${url}`);
      }
      return { ok: true, status: 200, async json() { return data; } };
    },
  };
  vm.runInNewContext(source, context, { filename: 'app.js' });
  return { nodes, requests, context, listeners };
}

test('initial page requests paginated game summaries and does not load full games/tasks', async () => {
  const { requests, nodes } = makeHarness();
  for (let attempt = 0; attempt < 50 && !requests.some(url => url.includes('/api/formsets?')); attempt++)
    await new Promise(resolve => setTimeout(resolve, 0));
  assert.ok(requests.includes('/api/games?page=1&pageSize=20'));
  assert.ok(requests.includes('/api/formsets?gameId=2&page=1&pageSize=20'));
  assert.equal(requests.some(url => url === '/api/games'), false);
  assert.equal(requests.some(url => url.startsWith('/api/tasks')), false);
  assert.equal(nodes.get('#statGames').textContent, 2);
  assert.equal(nodes.get('#statTasks').textContent, 3);
  assert.equal(nodes.get('#gamesList').innerHTML.includes('Game 2'), true);
});

test('opening the Sets tab fetches one scoped task list without refetching visible sets', async () => {
  const { requests, listeners } = makeHarness();
  for (let attempt = 0; attempt < 50 && !requests.some(url => url.includes('/api/formsets?')); attempt++)
    await new Promise(resolve => setTimeout(resolve, 0));
  const formSetRequestsBefore = requests.filter(url => url.startsWith('/api/formsets?')).length;
  const click = listeners.get('click');
  await click({ target: { closest(selector) {
    return selector === '[data-tab]' ? { dataset: { tab: 'sets' } } : null;
  } } });
  for (let attempt = 0; attempt < 50 && !requests.some(url => url === '/api/tasks?gameId=2'); attempt++)
    await new Promise(resolve => setTimeout(resolve, 0));
  assert.ok(requests.includes('/api/tasks?gameId=2'));
  assert.equal(requests.filter(url => url.startsWith('/api/formsets?')).length, formSetRequestsBefore);
});

test('opening a game selector loads full game metadata on demand', async () => {
  const { requests, nodes } = makeHarness();
  for (let attempt = 0; attempt < 50 && !requests.some(url => url.startsWith('/api/games?')); attempt++)
    await new Promise(resolve => setTimeout(resolve, 0));
  await nodes.get('#taskFilter').onfocus();
  assert.equal(requests.includes('/api/games'), true);
  assert.match(nodes.get('#taskFilter').innerHTML, /Game 1/);
});

test('prepare-form применяет ответ локально, сохраняет состояние и позицию при последовательных нажатиях', async () => {
  const { context, requests, nodes } = makeHarness();
  for (let attempt = 0; attempt < 50 && !requests.some(url => url.includes('/api/formsets?')); attempt++)
    await new Promise(resolve => setTimeout(resolve, 0));
  await new Promise(resolve => setImmediate(resolve));
  requests.length = 0;

  const scrolls = [];
  context.window.scrollX = 12;
  context.window.scrollY = 500;
  context.window.scrollTo = (left, top) => scrolls.push([left, top]);
  context.fetch = async (url, options = {}) => {
    const parsed = new URL(url, 'http://localhost');
    requests.push(parsed.pathname + parsed.search);
    const match = parsed.pathname.match(/^\/api\/forms\/(101|102)\/prepare$/);
    if (match && options.method === 'POST') {
      const id = Number(match[1]);
      return {
        ok: true, status: 200,
        json: async () => ({ id, formSetId: 7, taskId: id === 101 ? 5 : 6, status: 'Prepared', createdAt: '2026-01-01T00:00:00Z' }),
      };
    }
    throw new Error(`Unexpected fixture URL after prepare: ${url}`);
  };
  vm.runInContext(`
    state.games = [{ id: 2, name: 'Game 2', status: 'Published', taskCount: 2, publishedTaskCount: 2, createdAt: '2026-01-01T00:00:00Z' }];
    state.gameOptions = state.games;
    state.tasks = [];
    state.sets = [{ id: 7, gameId: 2, teamId: 'team-1', status: 'Created', createdAt: '2026-01-01T00:00:00Z' }];
    state.details = { 7: { forms: [
      { id: 101, formSetId: 7, taskId: 5, taskTitle: 'Task 1', status: 'Created', createdAt: '2026-01-01T00:00:00Z' },
      { id: 102, formSetId: 7, taskId: 6, taskTitle: 'Task 2', status: 'Created', createdAt: '2026-01-01T00:00:00Z' }
    ] } };
    state.loadedFormSets = new Set([7]);
    state.tab = 'sets'; state.setGameId = 2; state.taskGameId = 1; state.setPage = 1; state.setTotal = 1;
    state.selectedGame = 2; state.selectedTask = 5;
  `, context);

  await vm.runInContext("run('prepare-form', 101, null)", context);
  await vm.runInContext("run('prepare-form', 102, null)", context);

  assert.deepEqual(requests, ['/api/forms/101/prepare', '/api/forms/102/prepare']);
  assert.equal(vm.runInContext('state.details[7].forms.map(form => form.status).join(",")', context), 'Prepared,Prepared');
  assert.equal(vm.runInContext('state.setGameId', context), 2);
  assert.equal(vm.runInContext('state.taskGameId', context), 1);
  assert.equal(vm.runInContext('state.selectedGame', context), 2);
  assert.equal(vm.runInContext('state.selectedTask', context), 5);
  assert.deepEqual(scrolls, [[12, 500], [12, 500]]);
  assert.match(nodes.get('#setsList').innerHTML, /Prepared/);
  assert.doesNotMatch(nodes.get('#setsList').innerHTML, /data-action="prepare-form"/);
  assert.match(nodes.get('#toast').textContent, /Форма подготовлена/);
});

test('ошибка prepare-form не меняет статус и допускает повтор без перезагрузки', async () => {
  const { context, requests, listeners } = makeHarness();
  for (let attempt = 0; attempt < 50 && !requests.some(url => url.includes('/api/formsets?')); attempt++)
    await new Promise(resolve => setTimeout(resolve, 0));
  for (let attempt = 0; attempt < 5; attempt++) await new Promise(resolve => setImmediate(resolve));
  requests.length = 0;
  let shouldFail = true;
  const toasts = [];
  context.render = () => {};
  context.toast = (message, error) => toasts.push({ message, error });
  context.window.scrollTo = () => {};
  context.fetch = async (url, options = {}) => {
    requests.push(url);
    if (shouldFail) return { ok: false, status: 500, json: async () => ({ error: 'prepare failed' }) };
    return { ok: true, status: 200, json: async () => ({ id: 101, formSetId: 7, status: 'Prepared' }) };
  };
  vm.runInContext(`
    state.details = { 7: { forms: [{ id: 101, formSetId: 7, status: 'Created' }] } };
    state.sets = [{ id: 7, status: 'Created' }];
  `, context);

  const action = {
    dataset: { action: 'prepare-form', id: '101' }, disabled: false,
    closest(selector) { return selector === '[data-action]' ? action : null; },
  };
  let prevented = false;
  const click = listeners.get('click');
  await click({ target: action, preventDefault() { prevented = true; } });
  assert.equal(prevented, true);
  assert.equal(action.disabled, false);
  assert.equal(vm.runInContext('state.details[7].forms[0].status', context), 'Created');
  assert.match(toasts.at(-1).message, /prepare failed/);
  assert.equal(toasts.at(-1).error, true);

  shouldFail = false;
  await click({ target: action, preventDefault() {} });
  assert.equal(vm.runInContext('state.details[7].forms[0].status', context), 'Prepared');
  assert.equal(action.disabled, false);
  assert.equal(requests.length, 2);
  assert.match(toasts.at(-1).message, /Форма подготовлена/);
});

test('status update changes only the affected form row', async () => {
  const { context } = makeHarness();
  for (let attempt = 0; attempt < 5; attempt++) await new Promise(resolve => setImmediate(resolve));
  let renderCalls = 0;
  context.render = () => { renderCalls += 1; };
  const badgeNode = { outerHTML: '' };
  let prepareRemoved = 0;
  const prepareButton = { remove() { prepareRemoved += 1; } };
  const row = {
    querySelector(selector) {
      if (selector === '.badge') return badgeNode;
      if (selector === '[data-action="prepare-form"]') return prepareButton;
      return null;
    },
  };
  context.testButton = { closest: (selector) => (selector === '.form-row' ? row : null) };
  vm.runInContext(`
    state.details = { 7: { forms: [{ id: 101, status: 'Prepared' }] } };
    updateFormRow(state.details[7].forms[0], testButton);
  `, context);

  assert.equal(renderCalls, 0);
  assert.equal(prepareRemoved, 1);
  assert.match(badgeNode.outerHTML, /badge Prepared/);
});

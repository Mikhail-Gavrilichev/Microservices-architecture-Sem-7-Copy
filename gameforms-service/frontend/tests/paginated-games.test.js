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

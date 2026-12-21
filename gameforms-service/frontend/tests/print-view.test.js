'use strict';
/* Печать комплекта: документ берётся из API с LRU-кэшем, а не собирается из локального состояния. */

const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

const frontendDir = path.resolve(__dirname, '..');
const html = fs.readFileSync(path.join(frontendDir, 'index.html'), 'utf8');
const source = Array.from(html.matchAll(/<script src="\/([^"]+\.js)" defer><\/script>/g),
  (match) => fs.readFileSync(path.join(frontendDir, match[1]), 'utf8')).join('\n');

function createNode() {
  return {
    innerHTML: '', textContent: '', value: '', disabled: false, className: '', dataset: {},
    elements: {
      gameId: { innerHTML: '', value: '', disabled: false, addEventListener() {} },
      name: { value: '' }, description: { value: '' },
    },
    classList: { toggle() {} },
    addEventListener() {},
    closest() { return null; },
    showModal() {}, close() {}, reset() {},
  };
}

function makeHarness() {
  const nodes = new Map();
  const node = (selector) => {
    if (!nodes.has(selector)) nodes.set(selector, createNode());
    return nodes.get(selector);
  };
  const requests = [];
  const popups = [];
  let printResponse = { status: 200, cache: 'MISS', body: null };
  const printable = {
    setId: 42, gameId: 1, gameName: 'Весенний квиз', teamId: 'team-1', status: 'Prepared',
    rules: 'На ответ две минуты', formRules: 'Пишите разборчиво', generatedAt: '2026-12-20T10:00:00Z',
    forms: [{
      formId: 101, taskId: 5, taskTitle: 'Столица Франции', condition: 'Назовите столицу Франции',
      points: 7, status: 'Prepared',
    }],
  };
  printResponse.body = printable;
  const openWindow = () => {
    if (printResponse.blocked) return null;
    const popup = {
      written: '', closed: false, printed: false, focused: false,
      document: { write(value) { popup.written += String(value); }, close() {} },
      focus() { popup.focused = true; }, print() { popup.printed = true; }, close() { popup.closed = true; },
    };
    popups.push(popup);
    return popup;
  };
  const context = {
    console, URLSearchParams, Date, Map, Set, Promise, Math, Number, String, Object, RegExp,
    sessionStorage: {
      getItem(key) { return key === 'gameforms.organizerApiKey' ? 'organizer-test-key' : null; },
      setItem() {}, removeItem() {},
    },
    document: {
      querySelector: node,
      querySelectorAll() { return [{ classList: { toggle() {} }, dataset: { tab: 'games' } }]; },
      addEventListener() {}, getElementById: node,
    },
    window: { prompt() { return ''; }, open: openWindow },
    setTimeout, clearTimeout,
    fetch: async (url, options = {}) => {
      const parsed = new URL(url, 'http://localhost');
      requests.push({ path: parsed.pathname + parsed.search, headers: options.headers || {}, method: options.method || 'GET' });
      let status = 200;
      let data;
      let headers = { get: () => null };
      if (parsed.pathname === `/api/formsets/42/print`) {
        status = printResponse.status;
        data = status < 400 ? printResponse.body : { error: 'Набор форм не найден.' };
        const cache = printResponse.cache;
        headers = { get: (name) => (name === 'X-Print-Cache' ? cache : null) };
      } else if (parsed.pathname === '/api/games') {
        data = parsed.searchParams.has('page')
          ? { items: [], page: 1, pageSize: 20, totalCount: 0, publishedGameCount: 0, taskCount: 0, publishedTaskCount: 0 }
          : [];
      } else if (parsed.pathname === '/api/formsets') {
        data = { items: [], totalCount: 0, page: 1, pageSize: 20 };
      } else {
        throw new Error(`Unexpected fixture URL: ${url}`);
      }
      return { ok: status < 400, status, headers, async json() { return data; } };
    },
  };
  vm.createContext(context);
  vm.runInContext(source, context);
  for (let attempt = 0; attempt < 50 && requests.some((r) => r.path.startsWith('/api/games?')) === false; attempt += 1) {
    // Ждём фоновый refresh(), чтобы он не смешивался с проверяемым запросом печати.
  }
  return { context, nodes, requests, popups, printResponse };
}

test('printView берёт готовый документ из GET /formsets/{id}/print и печатает его', async () => {
  const harness = makeHarness();
  await new Promise((resolve) => setImmediate(resolve));
  const requestsBefore = harness.requests.length;
  await vm.runInContext('printView(42)', harness.context);

  const printRequests = harness.requests.slice(requestsBefore).filter((r) => r.path === '/api/formsets/42/print');
  assert.equal(printRequests.length, 1);
  assert.equal(printRequests[0].headers['X-Organizer-Key'], 'organizer-test-key');
  const popup = harness.popups[0];
  assert.ok(popup, 'окно печати должно открыться');
  assert.equal(popup.written.includes('Весенний квиз'), true);
  assert.equal(popup.written.includes('На ответ две минуты'), true);
  assert.equal(popup.written.includes('Пишите разборчиво'), true);
  assert.equal(popup.written.includes('Столица Франции'), true);
  assert.equal(popup.written.includes('Назовите столицу Франции'), true);
  assert.equal(popup.written.includes('101'), true);
  assert.equal(popup.written.includes('7 балл.'), true);
  assert.equal(popup.written.includes('team-1'), true);
  assert.equal(popup.printed, true);
  assert.equal(popup.focused, true);
  assert.match(harness.nodes.get('#toast').textContent, /сформирован/i);
});

test('printView сообщает о попадании в кэш печати', async () => {
  const harness = makeHarness();
  await new Promise((resolve) => setImmediate(resolve));
  harness.printResponse.cache = 'HIT';
  await vm.runInContext('printView(42)', harness.context);
  assert.match(harness.nodes.get('#toast').textContent, /кэш/i);
});

test('printView закрывает окно и показывает ошибку, если API недоступен', async () => {
  const harness = makeHarness();
  await new Promise((resolve) => setImmediate(resolve));
  harness.printResponse.status = 404;
  await vm.runInContext('printView(42)', harness.context);
  const popup = harness.popups[0];
  assert.ok(popup);
  assert.equal(popup.closed, true);
  assert.equal(popup.written, '');
  assert.equal(popup.printed, false);
  assert.match(harness.nodes.get('#toast').textContent, /Не удалось подготовить лист печати/);
  assert.match(harness.nodes.get('#toast').textContent, /Набор форм не найден/);
});

test('printView не обращается к API, если всплывающее окно запрещено', async () => {
  const harness = makeHarness();
  await new Promise((resolve) => setImmediate(resolve));
  harness.printResponse.blocked = true;
  const before = harness.requests.length;
  await vm.runInContext('printView(42)', harness.context);
  assert.equal(harness.requests.length, before);
  assert.match(harness.nodes.get('#toast').textContent, /всплывающие окна/i);
});

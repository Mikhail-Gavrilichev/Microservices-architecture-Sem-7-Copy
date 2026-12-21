'use strict';
/* Фото участника: сжатие на телефоне и последние 3 версии в браузере. */

const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

const frontendDir = path.join(__dirname, '..');

function loadPhotoHelpers(extra = {}) {
  const html = fs.readFileSync(path.join(frontendDir, 'index.html'), 'utf8');
  const scripts = Array.from(html.matchAll(/<script src="\/([^"]+\.js)" defer><\/script>/g), m => m[1]);
  const photoScript = scripts.find(name => name === 'photos.js');
  const source = photoScript ? fs.readFileSync(path.join(frontendDir, photoScript), 'utf8') : '';
  const context = {
    console, Promise, Math, Number, String, Object, Array, JSON, Error, Date,
    setTimeout, clearTimeout,
    // Достаточно заглушек, чтобы boot() не мешал проверке функций модуля фото.
    document: {
      querySelector: () => ({ elements: {}, addEventListener() {}, hidden: false, textContent: '', innerHTML: '' }),
      querySelectorAll: () => [],
      addEventListener() {},
      createElement: () => ({ getContext: () => ({ drawImage() {} }), toBlob(cb) { cb({ size: 10, type: 'image/jpeg' }); } }),
    },
    localStorage: { getItem: () => null, setItem() {}, removeItem() {} },
    sessionStorage: { getItem: () => null, setItem() {}, removeItem() {} },
    fetch: async () => ({ ok: true, json: async () => ({}) }),
    window: {},
    URL: { createObjectURL: () => 'blob:test', revokeObjectURL() {} },
    ...extra,
  };
  vm.createContext(context);
  vm.runInContext(source, context);
  return context;
}

test('resizeDimensions сохраняет пропорции и ограничивает большую сторону', () => {
  const ctx = loadPhotoHelpers();
  assert.equal(typeof ctx.resizeDimensions, 'function');
  assert.deepEqual(JSON.parse(JSON.stringify(ctx.resizeDimensions(4000, 3000, 2000))), { width: 2000, height: 1500 });
  assert.deepEqual(JSON.parse(JSON.stringify(ctx.resizeDimensions(800, 600, 2000))), { width: 800, height: 600 });
});

test('keepLastPhotoVersions оставляет только три последние версии', () => {
  const ctx = loadPhotoHelpers();
  assert.equal(typeof ctx.keepLastPhotoVersions, 'function');
  const list = [];
  for (let i = 1; i <= 4; i += 1) list.push({ version: `v${i}`, preview: `data:${i}` });
  const kept = ctx.keepLastPhotoVersions(list);
  assert.deepEqual(Array.from(kept, item => item.version), ['v2', 'v3', 'v4']);
});

test('compressPhotoFile не трогает маленький файл', async () => {
  const ctx = loadPhotoHelpers();
  assert.equal(typeof ctx.compressPhotoFile, 'function');
  const small = { name: 'small.png', type: 'image/png', size: 100_000 };
  const result = await ctx.compressPhotoFile(small);
  assert.equal(result, small);
});

test('compressPhotoFile сжимает большое фото через canvas', async () => {
  class FakeFile {
    constructor(parts, name, options = {}) {
      this.parts = parts;
      this.name = name;
      this.type = options.type || '';
      this.size = parts.reduce((sum, part) => sum + (part.size || 0), 0);
    }
  }
  const ctx = loadPhotoHelpers({
    File: FakeFile,
    createImageBitmap: async () => ({ width: 4000, height: 3000, close() {} }),
    document: {
      querySelector: () => ({ elements: {}, addEventListener() {}, hidden: false, textContent: '', innerHTML: '' }),
      querySelectorAll: () => [],
      addEventListener() {},
      createElement: () => ({
        width: 0, height: 0,
        getContext: () => ({ drawImage() {} }),
        toBlob(callback, type, quality) {
          assert.equal(type, 'image/jpeg');
          assert.ok(quality > 0 && quality <= 1);
          callback({ size: 222_000, type });
        },
      }),
    },
  });
  const big = { name: 'big.png', type: 'image/png', size: 5_000_000 };
  const result = await ctx.compressPhotoFile(big);
  assert.equal(result.name, 'big.jpg');
  assert.equal(result.type, 'image/jpeg');
  assert.equal(result.size, 222_000);
});

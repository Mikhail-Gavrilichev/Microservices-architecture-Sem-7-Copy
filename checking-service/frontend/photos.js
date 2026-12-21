'use strict';

/* Фото участника: сжатие больших снимков на устройстве и последние 3 версии в браузере. */

const PHOTO_HISTORY_LIMIT = 3;
const PHOTO_COMPRESS_THRESHOLD = 1_000_000;
const PHOTO_MAX_SIDE = 2000;
const PHOTO_HISTORY_KEY = 'verdict.photoHistory';

function resizeDimensions(width, height, maxSide = PHOTO_MAX_SIDE) {
  const w = Number(width) || 0;
  const h = Number(height) || 0;
  if (w <= 0 || h <= 0 || w <= maxSide && h <= maxSide) return { width: w, height: h };
  const scale = maxSide / Math.max(w, h);
  return { width: Math.max(1, Math.round(w * scale)), height: Math.max(1, Math.round(h * scale)) };
}

function keepLastPhotoVersions(list, limit = PHOTO_HISTORY_LIMIT) {
  const items = Array.isArray(list) ? list : [];
  return items.slice(-Math.max(1, limit));
}

function shouldCompressPhoto(file) {
  return Boolean(file && /^image\/(jpeg|png)$/i.test(file.type || '')
    && Number(file.size) > PHOTO_COMPRESS_THRESHOLD);
}

function canvasToBlob(canvas, type, quality) {
  return new Promise((resolve) => {
    if (typeof canvas.toBlob === 'function') {
      canvas.toBlob((blob) => resolve(blob), type, quality);
      return;
    }
    if (typeof canvas.convertToBlob === 'function') {
      canvas.convertToBlob({ type, quality }).then(resolve, () => resolve(null));
      return;
    }
    resolve(null);
  });
}

function loadImageElement(url) {
  return new Promise((resolve, reject) => {
    if (typeof Image !== 'function') { reject(new Error('Image недоступен')); return; }
    const image = new Image();
    image.onload = () => resolve(image);
    image.onerror = () => reject(new Error('Не удалось открыть изображение'));
    image.src = url;
  });
}

async function compressPhotoFile(file) {
  if (!shouldCompressPhoto(file)) return file;
  let source = null;
  let objectUrl = null;
  try {
    let width;
    let height;
    if (typeof createImageBitmap === 'function') {
      source = await createImageBitmap(file);
      width = source.width;
      height = source.height;
    } else {
      objectUrl = URL.createObjectURL(file);
      source = await loadImageElement(objectUrl);
      width = source.naturalWidth || source.width;
      height = source.naturalHeight || source.height;
    }
    const size = resizeDimensions(width, height, PHOTO_MAX_SIDE);
    const canvas = document.createElement('canvas');
    canvas.width = size.width;
    canvas.height = size.height;
    const context = canvas.getContext('2d');
    if (!context) return file;
    context.drawImage(source, 0, 0, size.width, size.height);
    if (typeof source.close === 'function') source.close();
    const blob = await canvasToBlob(canvas, 'image/jpeg', 0.82);
    if (!blob || !blob.size || (file.size && blob.size >= file.size)) return file;
    const name = String(file.name || 'photo').replace(/\.[^.]+$/, '') + '.jpg';
    if (typeof File === 'function') return new File([blob], name, { type: 'image/jpeg', lastModified: Date.now() });
    return blob;
  } catch {
    return file;
  } finally {
    if (objectUrl && typeof URL !== 'undefined' && URL.revokeObjectURL) URL.revokeObjectURL(objectUrl);
  }
}

function readPhotoHistoryMap() {
  try {
    const raw = localStorage.getItem(PHOTO_HISTORY_KEY);
    const parsed = raw ? JSON.parse(raw) : {};
    return parsed && typeof parsed === 'object' && !Array.isArray(parsed) ? parsed : {};
  } catch { return {}; }
}

function writePhotoHistoryMap(map) {
  try { localStorage.setItem(PHOTO_HISTORY_KEY, JSON.stringify(map)); } catch { /* переполнение хранилища не блокирует отправку */ }
}

function rememberPhotoVersion(submissionId, version, preview) {
  const map = readPhotoHistoryMap();
  const list = keepLastPhotoVersions([
    ...(Array.isArray(map[submissionId]) ? map[submissionId] : []),
    { version: version || '', preview: preview || '', savedAt: Date.now() },
  ]);
  map[submissionId] = list;
  writePhotoHistoryMap(map);
  return list;
}

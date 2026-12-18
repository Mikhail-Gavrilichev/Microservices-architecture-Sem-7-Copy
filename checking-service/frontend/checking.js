async function loadCheck() {
  showView('check');
  state.myChecks = [];
  state.queue = [];
  state.finished = false;
  rebuildPool();
  restorePosition();
  renderCheck();

  try {
    state.judges = await api('/judges');
    const role = state.user.role === 'senior' ? 'SeniorJudge' : 'Judge';
    const name = state.user.name.trim().toLowerCase();
    const judge = state.judges.find((j) => j.role === role && j.name.trim().toLowerCase() === name);
    state.judgeId = judge ? judge.id : null;
    state.serverOk = true;
    if (state.judgeId) await fetchServerWork();
  } catch (error) {
    state.serverOk = false;
    toast('Сервер недоступен: ' + error.message, true);
  }
  renderJudgeNotice();
  renderCheck();
}

/* Обе роли получают только собственные назначения. */
async function fetchServerWork() {
  if (!state.judgeId) return 0;
  const checks = await api(`/judges/${state.judgeId}/checks`);
  state.myChecks = checks.filter((c) => c.status !== 'Completed' && c.status !== 'Declined');
  state.queue = [];
  // Назначение выполняет backend; свободная очередь доступна организатору.
  return mergeServerItems();
}

function checkToItem(check) {
  return {
    key: 'check-' + check.id,
    kind: 'server',
    id: check.id,
    check,
    taskId: check.taskId,
    formId: check.formId,
    gameId: check.gameId,
    taskCondition: check.taskCondition,
    answer: check.answer,
    correctAnswer: check.correctAnswer,
    photoUrl: check.photoUrl,
    status: check.status,
  };
}

function serverItems() {
  return [...state.myChecks, ...state.queue].map(checkToItem);
}

/* Добавляет новые серверные работы в пул, сохраняя уже показанные (и проверенные). */
function mergeServerItems() {
  const index = new Map(state.pool.map((item, at) => [item.key, at]));
  let added = 0;
  for (const item of serverItems()) {
    const at = index.get(item.key);
    if (at === undefined) {
      state.pool.push(item);
      index.set(item.key, state.pool.length - 1);
      added += 1;
    } else {
      Object.assign(state.pool[at], item);
    }
  }
  return added;
}

function rebuildPool() {
  state.pool = state.demo.map((demo) => ({
    key: 'demo-' + demo.id,
    kind: 'demo',
    id: demo.id,
    taskId: demo.taskId,
    formId: demo.formId,
    gameId: demo.gameId,
    taskCondition: demo.taskCondition,
    answer: demo.answer,
    correctAnswer: demo.correctAnswer,
    photoUrl: demo.photoUrl || null,
    status: 'demo',
  }));
  mergeServerItems();
}

function restorePosition() {
  const saved = readLS(LS.position, null);
  if (saved && typeof saved.key === 'string') {
    const at = state.pool.findIndex((item) => item.key === saved.key);
    if (at >= 0) { state.idx = at; state.finished = false; return; }
  }
  const firstOpen = state.pool.findIndex((item) => !state.decisions[item.key]);
  state.idx = firstOpen >= 0 ? firstOpen : 0;
  state.finished = false;
}

function go(index) {
  if (!state.pool.length) { state.idx = 0; state.finished = true; renderCheck(); return; }
  state.idx = Math.max(0, Math.min(index, state.pool.length - 1));
  state.finished = false;
  const item = state.pool[state.idx];
  writeLS(LS.position, { key: item.key });
  renderCheck();
}

function renderCheck() {
  const total = state.pool.length;
  const decided = state.pool.filter((item) => state.decisions[item.key]).length;
  $('#progressBox').hidden = total === 0;
  $('#counter').textContent = `${decided} / ${total}`;
  $('#progressFill').style.width = total ? Math.round((decided / total) * 100) + '%' : '0%';

  const item = state.pool[state.idx];
  const showDone = state.finished || !item;
  $('#pair').hidden = showDone;
  $('#decideBar').hidden = showDone;
  $('#doneView').hidden = !showDone;
  if (showDone) { renderDone(total, decided); return; }

  const decision = state.decisions[item.key];
  $('#workMeta').textContent = metaText(item);
  $('#answerText').textContent = item.answer || '(пусто)';
  $('#refText').textContent = item.correctAnswer || '—';
  $('#conditionText').textContent = item.taskCondition ? 'Условие: ' + item.taskCondition : '';
  $('#okBtn').disabled = Boolean(decision);
  $('#noBtn').disabled = Boolean(decision);
  $('#escalateBtn').hidden = !(item.kind === 'server' && item.status === 'Assigned' && !decision && state.judgeId);
  renderPhoto(item);
}

function metaText(item) {
  const parts = ['Работа #' + (item.check?.gameName ? item.formId : item.id)];
  if (item.check?.gameName) parts.push(item.check.gameName);
  if (item.taskId) parts.push('Задача #' + item.taskId);
  if (item.kind === 'demo') parts.push('тест');
  else if (item.status) parts.push(STATUS_LABEL[item.status] || item.status);
  const decision = state.decisions[item.key];
  if (decision) parts.push(decision === 'ok' ? '✓ уже проверено: зачёт' : '✕ уже проверено: незачёт');
  return parts.join(' · ');
}

function renderDone(total, decided) {
  const empty = total === 0;
  $('#doneTitle').textContent = empty ? 'Нет работ для проверки' : 'Все доступные работы проверены';
  $('#doneText').textContent = empty
    ? 'Работы появятся, когда участники подтвердят фотографии. Для проверки интерфейса можно создать тестовые работы.'
    : `Проверено ${decided} из ${total}. После обновления очереди могут появиться новые работы.`;
  $('#doneBack').hidden = empty;
  $('#doneDemo').hidden = !empty && decided < total;
}

/* --------------------------------------------------------- фотографии */

/* Приводим путь фото к виду, который отдаёт nginx: /api/... */
function photoSrc(url) {
  if (!url) return null;
  const value = String(url).trim();
  if (!value) return null;
  if (/^(data:|blob:)/i.test(value)) return value;
  if (/^https?:\/\//i.test(value)) {
    try {
      const parsed = new URL(value);
      // Абсолютная внутренняя ссылка (http://backend:8080/api/...) идёт через тот же nginx.
      return parsed.pathname + parsed.search;
    } catch { return value; }
  }
  return value.startsWith('/') ? value : '/' + value;
}

function renderPhoto(item) {
  const wrap = $('#photoWrap');
  wrap.textContent = '';
  const src = photoSrc(item.photoUrl);
  if (!src) {
    wrap.innerHTML = '<div class="photo-empty">Фотография не приложена</div>';
    return;
  }

  const button = document.createElement('button');
  button.type = 'button';
  button.className = 'photo-btn';
  button.title = 'Нажмите, чтобы увеличить';
  const img = document.createElement('img');
  img.className = 'photo';
  img.alt = 'Фотография работы';
  button.append(img);

  const hint = document.createElement('div');
  hint.className = 'photo-hint';
  hint.textContent = 'Нажмите на фото, чтобы увеличить';
  wrap.append(button, hint);

  img.addEventListener('error', () => showPhotoError(wrap, item));
  button.addEventListener('click', () => openZoom(img.src));
  setProtectedPhoto(img, src).catch(() => showPhotoError(wrap, item));
}

function showPhotoError(wrap, item) {
  wrap.innerHTML = '<div class="photo-error">Не удалось загрузить фотографию.'
    + '<div><button type="button" class="btn ghost small" id="photoRetry">Повторить</button></div></div>';
  $('#photoRetry').addEventListener('click', () => renderPhoto(item));
}

function openZoom(src) {
  const dialog = $('#zoomDialog');
  $('#zoomImg').src = src;
  if (typeof dialog.showModal === 'function') dialog.showModal();
  else dialog.setAttribute('open', '');
}

/* ------------------------------------------------------------ решения */

function setDecision(key, isCorrect) {
  state.decisions[key] = isCorrect ? 'ok' : 'bad';
  writeLS(LS.decisions, state.decisions);
}

async function decide(isCorrect) {
  const item = state.pool[state.idx];
  if (!item || state.finished || state.decisions[item.key]) return;

  if (item.kind === 'demo') {
    setDecision(item.key, isCorrect);
    advance();
    return;
  }

  $('#okBtn').disabled = true;
  $('#noBtn').disabled = true;
  try {
    await completeOnServer(item, isCorrect);
    setDecision(item.key, isCorrect);
    toast(isCorrect ? 'Зачёт — следующая работа' : 'Незачёт — следующая работа');
    advance();
  } catch (error) {
    toast(error.message, true);
    renderCheck();
  }
}

/* Зачёт/незачёт одной работой: принять (если нужно) и сразу завершить проверку. */
async function completeOnServer(item, isCorrect) {
  if (!state.judgeId) throw new Error('Нет члена жюри на сервере. Создайте его кнопкой ниже.');
  const check = item.check;
  const status = check.status;
  if (status === 'Assigned' || status === 'Escalated') {
    await api(`/checks/${check.id}/accept`, 'POST', { judgeId: state.judgeId });
    check.status = item.status = 'Accepted';
  }
  await api(`/checks/${check.id}/complete`, 'POST', {
    judgeId: state.judgeId,
    isCorrect,
    comment: '', // Баллы рассчитывает backend по сохранённой стоимости задачи.
  });
  check.status = 'Completed';
  item.status = 'Completed';
}

async function advance(from = state.idx) {
  for (let at = from + 1; at < state.pool.length; at += 1) {
    if (!state.decisions[state.pool[at].key]) { go(at); return; }
  }
  // Дошли до конца списка — один раз спрашиваем сервер о новых работах.
  if (state.judgeId) {
    try {
      const added = await fetchServerWork();
      if (added) {
        for (let at = from + 1; at < state.pool.length; at += 1) {
          if (!state.decisions[state.pool[at].key]) { go(at); return; }
        }
      }
    } catch { /* остаёмся на месте, жюри увидит текущую работу */ }
  }
  const firstOpen = state.pool.findIndex((item) => !state.decisions[item.key]);
  if (firstOpen >= 0) { go(firstOpen); return; }
  state.finished = true;
  renderCheck();
}

async function passToSenior() {
  const item = state.pool[state.idx];
  if (!item || item.kind !== 'server' || item.status !== 'Assigned' || !state.judgeId) return;
  try {
    await api(`/checks/${item.id}/decline`, 'POST', { judgeId: state.judgeId });
    const at = state.pool.findIndex((it) => it.key === item.key);
    if (at >= 0) state.pool.splice(at, 1);
    state.finished = false;
    state.idx = Math.max(0, at - 1);
    toast('Работа передана старшему жюри.');
    await advance(state.idx);
  } catch (error) {
    toast(error.message, true);
  }
}

/* Плашка «нет члена жюри на сервере» — только когда реальные работы недоступны. */
function renderJudgeNotice() {
  const box = $('#judgeNotice');
  if (state.judgeId) { box.hidden = true; box.textContent = ''; return; }
  if (!state.serverOk) {
    box.hidden = false;
    box.textContent = 'Сервер недоступен — доступны только тестовые работы (создаются в браузере).';
    return;
  }
  const role = state.user.role === 'senior' ? 'SeniorJudge' : 'Judge';
  const candidates = state.judges.filter((j) => j.role === role);
  box.hidden = false;
  box.innerHTML = `<span>На сервере нет члена жюри «${esc(state.user.name)}»: тестовые работы доступны всегда, реальные — после создания члена жюри.</span>
    <button type="button" class="btn small" id="createJudgeBtn">Создать члена жюри «${esc(state.user.name)}»</button>
    ${candidates.length ? `<select id="pickJudge"><option value="">Выбрать существующего</option>${candidates.map((j) => `<option value="${j.id}">${esc(j.name)}</option>`).join('')}</select>` : ''}`;
  $('#createJudgeBtn').addEventListener('click', createJudgeForUser);
  const pick = $('#pickJudge');
  if (pick) {
    pick.addEventListener('change', async () => {
      if (!pick.value) return;
      state.judgeId = Number(pick.value);
      try { await fetchServerWork(); } catch (error) { toast(error.message, true); }
      restorePosition();
      renderJudgeNotice();
      renderCheck();
    });
  }
}

async function createJudgeForUser() {
  const role = state.user.role === 'senior' ? 'SeniorJudge' : 'Judge';
  try {
    const judge = await api('/judges', 'POST', { name: state.user.name.trim(), role, isAvailable: true });
    state.judges = await api('/judges');
    state.judgeId = judge.id;
    await fetchServerWork();
    restorePosition();
    renderJudgeNotice();
    renderCheck();
    toast('Член жюри создан — доступны реальные работы.');
  } catch (error) {
    toast(error.message, true);
  }
}

/* =====================================================================
   ТЕСТОВЫЕ РАБОТЫ (только фронтенд, localStorage)
   ===================================================================== */

const DEMO_TASKS = [
  { gameId: 1, formId: 101, taskId: 1, condition: 'Назовите столицу Франции.', correct: 'Париж' },
  { gameId: 1, formId: 102, taskId: 2, condition: 'Сколько будет 7 × 8?', correct: '56' },
  { gameId: 1, formId: 103, taskId: 3, condition: 'Какой химический символ у воды?', correct: 'H₂O' },
];

const DEMO_ANSWERS = {
  1: {
    correct: ['Париж', 'париж', ' Париж ', 'Париж, Франция'],
    wrong: ['Лондон', 'Прага', 'Парижж', 'Парижск', 'Нью-Йорк', 'Париж?'],
  },
  2: {
    correct: ['56', '56.', '56 (семью восемь)'],
    wrong: ['48', '54', '5 6', 'пятьдесят шесть', '15', '58'],
  },
  3: {
    correct: ['H₂O', 'H2O', 'h2o', 'Вода — H2O'],
    wrong: ['CO2', 'H2O2', 'O2', 'Н2О2', 'HO'],
  },
};

const DEMO_EXPLANATION = 'Сравнил с эталоном, ответ совпадает полностью.';

function wrapText(text, width) {
  const words = String(text).split(/\s+/);
  const lines = [];
  let line = '';
  for (const word of words) {
    if ((line + ' ' + word).trim().length > width) { lines.push(line.trim()); line = word; }
    else line += ' ' + word;
  }
  if (line.trim()) lines.push(line.trim());
  return lines;
}

/* Простая «фотография» работы в виде SVG data URL — без обращений на сервер. */
function demoPhoto(task, answer, index) {
  const lines = wrapText(answer.replace(/\n/g, ' '), 24).slice(0, 3);
  const svg = `<svg xmlns="http://www.w3.org/2000/svg" width="720" height="420" viewBox="0 0 720 420">
<rect width="720" height="420" fill="#fffdf6"/>
<rect x="18" y="18" width="684" height="384" fill="none" stroke="#e2dccb" stroke-width="2"/>
<text x="44" y="62" font-family="Arial, sans-serif" font-size="18" fill="#8a8578">Форма № ${task.formId} · тестовая работа ${index}</text>
<line x1="44" y1="80" x2="676" y2="80" stroke="#e2dccb" stroke-width="2"/>
<text x="44" y="124" font-family="Arial, sans-serif" font-size="22" fill="#4c5a66">${esc(task.condition)}</text>
${lines.map((line, n) => `<text x="44" y="${196 + n * 64}" font-family="Georgia, serif" font-size="44" fill="#1b3f6b">${esc(line)}</text>`).join('')}
<text x="44" y="368" font-family="Arial, sans-serif" font-size="16" fill="#b0a898">Решение участника</text>
</svg>`;
  return 'data:image/svg+xml;charset=utf-8,' + encodeURIComponent(svg);
}

function buildDemoItems(count = 100) {
  const items = [];
  for (let n = 1; n <= count; n += 1) {
    const task = DEMO_TASKS[(n - 1) % DEMO_TASKS.length];
    const variants = DEMO_ANSWERS[task.taskId];
    const isRight = n % 2 === 0 || n % 5 === 0;          // ~60 % совпадает с эталоном
    const list = isRight ? variants.correct : variants.wrong;
    let answer = list[(n + task.taskId) % list.length];
    if (n % 17 === 0) answer = answer + '\nПояснение: ' + DEMO_EXPLANATION;
    items.push({
      id: n,
      teamId: 'demo-' + String(n).padStart(3, '0'),
      gameId: task.gameId,
      formId: task.formId,
      taskId: task.taskId,
      taskCondition: task.condition,
      correctAnswer: task.correct,
      answer,
      photoUrl: n % 12 === 0 ? demoPhoto(task, answer, n) : null,
    });
  }
  return items;
}

function createDemo(count = 100) {
  state.demo = buildDemoItems(count);
  writeLS(LS.demo, state.demo);
  rebuildPool();
  updateDemoInfo();
  const firstOpen = state.pool.findIndex((item) => !state.decisions[item.key]);
  go(firstOpen >= 0 ? firstOpen : 0);
  toast(`Создано ${count} тестовых работ (только в браузере).`);
}

function clearDemo() {
  for (const demo of state.demo) delete state.decisions['demo-' + demo.id];
  state.demo = [];
  localStorage.removeItem(LS.demo);
  writeLS(LS.decisions, state.decisions);
  rebuildPool();
  restorePosition();
  renderCheck();
  updateDemoInfo();
  toast('Тестовые работы удалены.');
}

function resetProgress() {
  state.decisions = {};
  writeLS(LS.decisions, state.decisions);
  localStorage.removeItem(LS.position);
  state.finished = false;
  state.idx = 0;
  renderCheck();
  toast('Локальный прогресс проверки сброшен.');
}

function updateDemoInfo() {
  const node = $('#demoInfo');
  if (node) node.textContent = state.demo.length ? `создано: ${state.demo.length}` : 'не созданы';
}

/* =====================================================================
   УЧАСТНИК
   ===================================================================== */

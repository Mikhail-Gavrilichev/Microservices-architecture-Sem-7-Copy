async function loadCheck() {
  const generation = state.sessionGeneration;
  const isCurrent = () => generation === state.sessionGeneration;
  showView('check');
  state.myChecks = [];
  state.queue = [];
  state.taskFilter = null;
  state.finished = false;
  rebuildPool();
  restorePosition();
  renderCheck();

  try {
    // В турнирном режиме идентификатор судьи определяет сервер по его ключу (/judges/me).
    // Совпадение по имени остаётся только демонстрационным fallback режима Demo.
    let me = null;
    try { me = await api('/judges/me'); } catch { me = null; }
    if (!isCurrent()) return;
    if (me && me.id) {
      state.judgeId = me.id;
      state.judges = [me];
    } else {
      state.judges = await api('/judges');
      if (!isCurrent()) return;
      const role = state.user.role === 'senior' ? 'SeniorJudge' : 'Judge';
      const name = state.user.name.trim().toLowerCase();
      const judge = state.judges.find((j) => j.role === role && j.name.trim().toLowerCase() === name);
      state.judgeId = judge ? judge.id : null;
    }
    state.serverOk = true;
    if (!isCurrent()) return;
    if (state.judgeId) await fetchServerWork();
  } catch (error) {
    if (!isCurrent()) return;
    state.serverOk = false;
    toast('Сервер недоступен: ' + error.message, true);
  }
  if (!isCurrent()) return;
  renderJudgeNotice();
  renderCheck();
}

/* Обе роли получают только собственные назначения. */
async function fetchServerWork() {
  if (!state.judgeId) return 0;
  const generation = state.sessionGeneration;
  const checks = await api(`/judges/${state.judgeId}/checks`);
  if (generation !== state.sessionGeneration) return 0;
  state.myChecks = checks.filter((c) => c.status !== 'Completed' && c.status !== 'Declined');
  state.queue = [];
  // Назначение выполняет backend; свободная очередь доступна организатору.
  // Ответ сервера об активном пуле authoritative: снятые работы исчезают из списка.
  return mergeServerItems(true);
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
    attempt: check.attempt,
    moderatorComment: check.moderatorComment || '',
    manualNote: check.manualNote || '',
    isManual: Boolean(check.isManual),
  };
}

function serverItems() {
  return [...state.myChecks, ...state.queue].map(checkToItem);
}

function matchesTaskFilter(item) {
  return state.taskFilter == null || String(item.taskId) === String(state.taskFilter);
}

function applyTaskFilter() {
  state.pool = (state.allPool || []).filter(matchesTaskFilter);
  if (state.idx >= state.pool.length) state.idx = Math.max(0, state.pool.length - 1);
}

/* Добавляет новые серверные работы в пул, сохраняя уже показанные (и проверенные).
   При authoritative-обновлении серверный список сверяется целиком: работа, которая больше
   не назначена этому судье и не завершена локально, удаляется из активного пула.
   История завершённых в этом браузере проверок (decisions) не удаляется. */
function mergeServerItems(authoritative = false) {
  if (!Array.isArray(state.allPool)) state.allPool = [];
  if (authoritative) {
    const assignedKeys = new Set(serverItems().map((item) => item.key));
    state.allPool = state.allPool.filter((item) =>
      item.kind !== 'server' || assignedKeys.has(item.key) || state.decisions[item.key]);
  }
  const index = new Map(state.allPool.map((item, at) => [item.key, at]));
  let added = 0;
  for (const item of serverItems()) {
    const at = index.get(item.key);
    if (at === undefined) {
      state.allPool.push(item);
      index.set(item.key, state.allPool.length - 1);
      if (matchesTaskFilter(item)) added += 1;
    } else {
      Object.assign(state.allPool[at], item);
    }
  }
  applyTaskFilter();
  return added;
}

function rebuildPool() {
  state.allPool = state.demo.map((demo) => ({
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

function renderTaskFilter() {
  const select = $('#judgeTaskFilter');
  if (!select) return;
  const ids = [...new Set((state.allPool || []).map((item) => item.taskId).filter((id) => id != null))]
    .map(String).sort((a, b) => Number(a) - Number(b));
  if (state.taskFilter != null && !ids.includes(String(state.taskFilter))) {
    state.taskFilter = null;
    applyTaskFilter();
  }
  const key = ids.join(',');
  if (select.dataset.optionsKey !== key) {
    select.innerHTML = '<option value="">Все задачи</option>'
      + ids.map((id) => `<option value="${esc(id)}">Задача #${esc(id)}</option>`).join('');
    select.dataset.optionsKey = key;
  }
  select.value = state.taskFilter == null ? '' : String(state.taskFilter);
}

function setTaskFilter(value) {
  state.taskFilter = value ? String(value) : null;
  applyTaskFilter();
  state.finished = false;
  const firstOpen = state.pool.findIndex((item) => !state.decisions[item.key]);
  go(firstOpen >= 0 ? firstOpen : 0);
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
  renderTaskFilter();
  const total = state.pool.length;
  const decided = state.pool.filter((item) => state.decisions[item.key]).length;
  $('#progressBox').hidden = total === 0;
  $('#counter').textContent = `${decided} / ${total}`;
  $('#progressFill').style.width = total ? Math.round((decided / total) * 100) + '%' : '0%';

  const item = state.pool[state.idx];
  const showDone = state.finished || !item;
  $('#moderatorComment').hidden = true;
  $('#pair').hidden = showDone;
  $('#decideBar').hidden = showDone;
  $('#doneView').hidden = !showDone;
  if (showDone) {
    $('#conditionReminder').textContent = '';
    renderDone(total, decided);
    return;
  }

  const decision = state.decisions[item.key];
  const condition = item.taskCondition || 'не указано';
  $('#workMeta').textContent = metaText(item);
  $('#answerText').textContent = item.answer || '(пусто)';
  $('#refText').textContent = item.correctAnswer || '—';
  $('#conditionText').textContent = 'Условие задачи: ' + condition;
  $('#conditionReminder').textContent = 'Напоминание условия: ' + condition;
  const notes = [];
  if (item.moderatorComment) notes.push('Комментарий модератора: ' + item.moderatorComment);
  if (item.manualNote) notes.push('Примечание ручного ввода: ' + item.manualNote);
  $('#moderatorComment').hidden = notes.length === 0;
  $('#moderatorComment').textContent = notes.join(' · ');
  $('#okBtn').disabled = Boolean(decision);
  $('#noBtn').disabled = Boolean(decision);
  $('#escalateBtn').hidden = !(item.kind === 'server' && item.status === 'Assigned' && !decision && state.judgeId);
  renderPhoto(item);
}

function metaText(item) {
  const parts = ['Работа #' + (item.check?.gameName ? item.formId : item.id)];
  if (item.check?.gameName) parts.push(item.check.gameName);
  if (item.taskId) parts.push('Задача #' + item.taskId);
  if (item.attempt) parts.push('попытка ' + item.attempt);
  if (item.kind === 'demo') parts.push('тест');
  else if (item.status) parts.push(STATUS_LABEL[item.status] || item.status);
  if (item.isManual) parts.push('ручной ввод');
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
    state.allPool = (state.allPool || []).filter((it) => it.key !== item.key);
    state.pool = state.pool.filter((it) => it.key !== item.key);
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
   УЧАСТНИК
   ===================================================================== */

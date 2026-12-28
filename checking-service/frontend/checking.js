async function loadCheck() {
  const generation = state.sessionGeneration;
  const isCurrent = () => generation === state.sessionGeneration;
  startAssignmentTicker();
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

/* ------------------------------------------------------------------ *
   Срок начала проверки (10 минут с момента назначения, серверный дедлайн).
   Дедлайн приходит от backend (startDeadlineAt; для старых назначений сервер
   выводит его из assignedAt + 10 минут), а обратный отсчёт калибруется по
   serverNow из того же ответа, а не только по часам браузера. Браузерный
   интервал лишь отображает оставшееся время и вовремя запрашивает у сервера
   актуальное состояние — освобождение выполняет сервер, поэтому закрытие
   вкладки или потеря сети на назначение не влияют.
   ------------------------------------------------------------------ */
// Fallback на случай ответов без assignmentTimeoutMinutes; длительность стадии
// приходит с сервера (настройка AssignmentStartTimeoutMinutes) и хранится в item.
const ASSIGNMENT_TIMEOUT_MS = 10 * 60 * 1000;
const ASSIGNMENT_WARNING_MS = 2 * 60 * 1000; // предупреждаем за 2 минуты до освобождения
const ASSIGNMENT_POLL_MS = 15 * 1000;        // периодическая сверка с сервером, пока экран открыт

function assignmentDeadlineMs(item) {
  if (!item || item.kind !== 'server') return null;
  // Стадии со сроком: ожидание начала (Assigned; у старшего — назначенный Escalated)
  // и ожидание завершения после accept (Accepted: принятая, но не завершённая работа
  // тоже освобождается по истечении стадии, если её не продлили). Показ работы
  // страницу не меняет; «началась проверка» — это уже Accepted.
  const awaitingStart = item.status === 'Assigned'
    || (item.status === 'Escalated' && item.judgeId != null);
  const acceptedStage = item.status === 'Accepted';
  if (!awaitingStart && !acceptedStage) return null;
  const deadline = item.startDeadlineAt ? Date.parse(item.startDeadlineAt) : NaN;
  if (Number.isFinite(deadline)) return deadline;
  const stageStart = Date.parse(item.acceptedAt || item.assignedAt || '');
  const timeoutMs = Number(item.assignmentTimeoutMinutes) > 0
    ? item.assignmentTimeoutMinutes * 60 * 1000
    : ASSIGNMENT_TIMEOUT_MS;
  return Number.isFinite(stageStart) ? stageStart + timeoutMs : null;
}

function assignmentRemainingMs(item, nowMs = Date.now()) {
  const deadline = assignmentDeadlineMs(item);
  if (deadline == null) return null;
  const offset = Number.isFinite(item.clockOffsetMs) ? item.clockOffsetMs : 0;
  return deadline - (nowMs + offset);
}

function assignmentPeriodKey(item) {
  return `${item.id}:${item.startDeadlineAt || item.assignedAt || ''}`;
}

function formatAssignmentRemaining(ms) {
  const totalSeconds = Math.max(0, Math.ceil(ms / 1000));
  return `${Math.floor(totalSeconds / 60)}:${String(totalSeconds % 60).padStart(2, '0')}`;
}

/* Обновляет отсчёт и предупреждение для текущей работы. По истечении срока один раз
   запрашивает серверное состояние: освобождённая работа исчезает из активного списка,
   а не остаётся на экране по локальному таймеру. */
function updateAssignmentTimer(item = state.pool[state.idx], nowMs = Date.now()) {
  const timerEl = $('#assignmentTimer');
  const warningEl = $('#assignmentWarning');
  const warningText = $('#assignmentWarningText');
  const extendBtn = $('#extendAssignmentBtn');
  if (!timerEl || !warningEl) return null;
  const remaining = item ? assignmentRemainingMs(item, nowMs) : null;
  const showTimer = remaining != null && !state.decisions[item.key];
  timerEl.hidden = !showTimer;
  const acceptedStage = Boolean(item && item.status === 'Accepted');
  if (showTimer) {
    timerEl.textContent = remaining > 0
      ? (acceptedStage
        ? `До автоматического снятия принятой работы осталось: ${formatAssignmentRemaining(remaining)}`
        : `До автоматического снятия работы осталось: ${formatAssignmentRemaining(remaining)}`)
      : (acceptedStage
        ? 'Срок завершения проверки истёк — обновляем ваш список работ…'
        : 'Срок начала проверки истёк — обновляем ваш список работ…');
  }
  const inWarning = showTimer && remaining > 0 && remaining <= ASSIGNMENT_WARNING_MS;
  warningEl.hidden = !inWarning;
  if (warningText) {
    warningText.textContent = inWarning
      ? (acceptedStage
        ? `Принятая работа будет автоматически снята через ${formatAssignmentRemaining(remaining)}, если вы не завершите проверку и не продлите время.`
        : `Работа будет автоматически снята через ${formatAssignmentRemaining(remaining)}, если вы не приступили к проверке и не продлили время.`)
      : '';
  }
  if (extendBtn) {
    extendBtn.disabled = !inWarning
      || Boolean(state.assignmentExtendInFlight && item
        && state.assignmentExtendInFlight[assignmentPeriodKey(item)]);
  }
  if (!showTimer) return remaining;
  if (remaining <= 0) {
    refreshAssignmentWork(item);
    return remaining;
  }
  if (inWarning) {
    // Предупреждение-toast — один раз на каждый период ожидания (ключ включает дедлайн:
    // после продления придёт новое предупреждение перед концом продлённого срока).
    if (!state.assignmentWarned) state.assignmentWarned = {};
    const key = assignmentPeriodKey(item);
    if (!state.assignmentWarned[key]) {
      state.assignmentWarned[key] = true;
      toast(acceptedStage
        ? `Принятая работа будет автоматически снята через ${formatAssignmentRemaining(remaining)}. Нажмите «Продлить время», чтобы продолжить завершение проверки.`
        : `Работа будет автоматически снята через ${formatAssignmentRemaining(remaining)}. Нажмите «Продлить время», если не приступили к проверке.`);
    }
  }
  return remaining;
}

async function refreshAssignmentWork(item) {
  if (!item || item.kind !== 'server' || !state.judgeId) return;
  if (!state.assignmentRefreshInFlight) state.assignmentRefreshInFlight = {};
  const key = assignmentPeriodKey(item) + '|expired';
  if (state.assignmentRefreshInFlight[key]) return;
  const lastAttempt = state.assignmentRefreshInFlight[key + '|at'] || 0;
  if (Date.now() - lastAttempt < 5000) return; // не долбим недоступный сервер каждые 500 мс
  state.assignmentRefreshInFlight[key] = true;
  state.assignmentRefreshInFlight[key + '|at'] = Date.now();
  const generation = state.sessionGeneration;
  const removedKey = item.key;
  try {
    await fetchServerWork();
    if (generation !== state.sessionGeneration) return;
    if (!state.allPool.some((it) => it.key === removedKey)) {
      toast('Срок начала проверки истёк: работа снята с вас и возвращена в очередь.', true);
    }
    renderCheck();
  } catch { /* периодический опрос повторит синхронизацию позже */ }
  finally { delete state.assignmentRefreshInFlight[key]; }
}

/* Периодическая авторитетная сверка: работу могли уже снять/переназначить на сервере
   раньше локального дедлайна, либо после освобождения диспетчер мог назначить новую. */
async function pollServerWorkIfNeeded(nowMs = Date.now(), force = false) {
  if (!state.judgeId || !state.user) return;
  if (!force && nowMs - (state.lastServerWorkAt || 0) < ASSIGNMENT_POLL_MS) return;
  state.lastServerWorkAt = nowMs;
  const generation = state.sessionGeneration;
  const currentKey = state.pool[state.idx] && state.pool[state.idx].key;
  try {
    await fetchServerWork();
    if (generation !== state.sessionGeneration) return;
    if (currentKey && !state.allPool.some((it) => it.key === currentKey)) {
      toast('Активная работа изменилась на сервере и удалена из вашего списка.', true);
    }
    renderCheck();
  } catch { /* следующий tick повторит опрос не раньше чем через ASSIGNMENT_POLL_MS */ }
}

async function assignmentTickerTick() {
  if (!state.user || (state.user.role !== 'judge' && state.user.role !== 'senior')) {
    updateAssignmentTimer(null);
    return;
  }
  updateAssignmentTimer();
  await pollServerWorkIfNeeded();
}

function startAssignmentTicker() {
  if (state.assignmentTimerId != null || typeof setInterval !== 'function') return;
  if (!state.lastServerWorkAt) state.lastServerWorkAt = Date.now();
  state.assignmentTimerId = setInterval(assignmentTickerTick, 500);
  // Вкладку могли свернуть/компьютер усыпить: по возвращении сразу сверяемся с сервером.
  if (!state.assignmentVisibilityBound && typeof document !== 'undefined'
    && typeof document.addEventListener === 'function') {
    state.assignmentVisibilityBound = true;
    document.addEventListener('visibilitychange', () => {
      if (!document.hidden) {
        updateAssignmentTimer();
        pollServerWorkIfNeeded(Date.now(), true).catch(() => {});
      }
    });
  }
}

/* Продление срока начала проверки на 10 минут от серверного времени.
   Только действующий проверяющий этой работы; повторное нажатие блокируется до ответа,
   а запоздавший ответ не применяется к чужой сессии. */
async function extendAssignmentTime() {
  const item = state.pool[state.idx];
  if (!item || item.kind !== 'server' || !state.judgeId || state.decisions[item.key]) return;
  if (assignmentDeadlineMs(item) == null) return;
  if (!state.assignmentExtendInFlight) state.assignmentExtendInFlight = {};
  const periodKey = assignmentPeriodKey(item);
  if (state.assignmentExtendInFlight[periodKey]) return;
  state.assignmentExtendInFlight[periodKey] = true;
  const generation = state.sessionGeneration;
  const button = $('#extendAssignmentBtn');
  if (button) button.disabled = true;
  try {
    const updated = await api(`/checks/${item.id}/extend`, 'POST', { judgeId: state.judgeId });
    if (generation !== state.sessionGeneration) return;
    // Опрос, начавшийся до продления, мог принести прежний дедлайн позже этого ответа:
    // увеличиваем seq, чтобы такой ответ был отброшен как устаревший.
    state.serverWorkSeq = (state.serverWorkSeq || 0) + 1;
    state.lastServerWorkAt = Date.now();
    const mineAt = state.myChecks.findIndex((c) => c.id === item.id);
    if (mineAt >= 0) state.myChecks[mineAt] = updated;
    const current = (state.allPool || []).find((it) => it.key === item.key);
    if (current && (updated.judgeId == null || updated.judgeId === state.judgeId)) {
      Object.assign(current, checkToItem(updated));
    }
    toast('Время продлено ещё на 10 минут.');
  } catch (error) {
    if (generation !== state.sessionGeneration) return;
    toast(error.message, true);
    // Например, сервер уже освободил работу: приводим список к серверному состоянию.
    try { await fetchServerWork(); } catch { /* renderCheck ниже покажет локальное состояние */ }
  } finally {
    delete state.assignmentExtendInFlight[periodKey];
    if (generation === state.sessionGeneration) renderCheck();
  }
}

/* Обе роли получают только собственные назначения. */
async function fetchServerWork() {
  if (!state.judgeId) return 0;
  const generation = state.sessionGeneration;
  const seq = (state.serverWorkSeq = (state.serverWorkSeq || 0) + 1);
  const checks = await api(`/judges/${state.judgeId}/checks`);
  // Устаревший ответ (позже начался другой запрос или было продление) не применяется:
  // иначе он мог бы воскресить уже освобождённую работу в активном списке.
  if (generation !== state.sessionGeneration || seq !== state.serverWorkSeq) return 0;
  state.myChecks = checks.filter((c) => c.status !== 'Completed' && c.status !== 'Declined');
  state.lastServerWorkAt = Date.now();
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
    judgeId: check.judgeId != null ? check.judgeId : null,
    assignedAt: check.assignedAt || null,
    acceptedAt: check.acceptedAt || null,
    startDeadlineAt: check.startDeadlineAt || null,
    assignmentTimeoutMinutes: check.assignmentTimeoutMinutes != null ? Number(check.assignmentTimeoutMinutes) : null,
    serverNow: check.serverNow || null,
    // Сдвиг клиентских часов относительно серверных на момент этого ответа:
    // обратный отсчёт остаётся верным даже при расхождении времени браузера и сервера.
    clockOffsetMs: (() => {
      const serverNowMs = check.serverNow ? Date.parse(check.serverNow) : NaN;
      return Number.isFinite(serverNowMs) ? serverNowMs - Date.now() : 0;
    })(),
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
    updateAssignmentTimer(null);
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
  // Передать работу можно и до начала (Assigned), и застряв после accept до complete (Accepted).
  $('#escalateBtn').hidden = !(item.kind === 'server'
    && (item.status === 'Assigned' || item.status === 'Accepted') && !decision && state.judgeId);
  updateAssignmentTimer(item);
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
    // Могла проиграть гонку освобождению/переназначению: синхронизируемся с сервером,
    // чтобы снятая работа не осталась на экране.
    if (state.judgeId) { try { await fetchServerWork(); } catch { /* показываем прежнее состояние */ } }
    renderCheck();
  }
}

/* Зачёт/незачёт одной работой: принять (если нужно) и сразу завершить проверку. */
async function completeOnServer(item, isCorrect) {
  if (!state.judgeId) throw new Error('Нет члена жюри на сервере. Создайте его кнопкой ниже.');
  const check = item.check;
  const status = check.status;
  if (status === 'Assigned' || status === 'Escalated') {
    const accepted = await api(`/checks/${check.id}/accept`, 'POST', { judgeId: state.judgeId });
    check.status = item.status = 'Accepted';
    // Началась стадия завершения: серверный дедлайн теперь про complete (если complete
    // ниже не дойдёт, работа освободится по истечении стадии, а не повиснет навсегда).
    item.startDeadlineAt = accepted && accepted.startDeadlineAt ? accepted.startDeadlineAt : null;
    item.acceptedAt = accepted && accepted.acceptedAt ? accepted.acceptedAt : null;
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
  if (!item || item.kind !== 'server'
    || (item.status !== 'Assigned' && item.status !== 'Accepted') || !state.judgeId) return;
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
    if (state.judgeId) { try { await fetchServerWork(); } catch { /* показываем прежнее состояние */ } }
    renderCheck();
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

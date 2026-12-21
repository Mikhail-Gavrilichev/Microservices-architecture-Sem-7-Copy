async function loadParticipant(page = state.submissionPage) {
  const generation = state.sessionGeneration;
  const isCurrent = () => generation === state.sessionGeneration;
  showView('participant');
  try {
    const result = await api(`/submissions?page=${page}&pageSize=${state.submissionPageSize}`);
    if (!isCurrent()) return; // ответ предыдущей сессии: не применяем к новой
    state.submissions = result.items;
    state.submissionPage = result.page;
    state.submissionTotal = result.totalCount;
    state.catalog = await api('/catalog/forms');
    if (!isCurrent()) return;
  } catch (error) {
    if (!isCurrent()) return;
    toast('Сервер недоступен: ' + error.message, true);
  }
  if (!isCurrent()) return;
  renderCatalog();
  renderSubmissions();
}

function renderCatalog() {
  const select = $('#submitForm').elements.catalog;
  const previous = select.value;
  select.innerHTML = '<option value="">Выберите форму</option>'
    + state.catalog.map((c) => `<option value="${c.formId}">${esc(c.gameName)} · ${esc(c.teamId)} · Форма #${c.formId} · Задача #${c.taskId}</option>`).join('');
  select.value = previous;
  describeCatalog();
}

function describeCatalog() {
  const value = $('#submitForm').elements.catalog.value;
  const entry = state.catalog.find((c) => String(c.formId) === value);
  $('#submitForm').elements.teamId.value = entry?.teamId || '';
  $('#catalogHint').textContent = entry ? 'Условие: ' + entry.condition : 'Выберите форму из каталога сервера.';
}

function renderSubmissions() {
  const list = state.submissions;
  const pageCount = Math.max(1, Math.ceil(state.submissionTotal / state.submissionPageSize));
  $('#subCount').textContent = state.submissionTotal ? `всего: ${state.submissionTotal}` : '';
  $('#subList').innerHTML = list.length
    ? list.map(submissionItem).join('')
    : '<p class="muted">Решений пока нет.</p>';
  $('#subPagination').hidden = state.submissionTotal <= state.submissionPageSize;
  $('#subPrev').disabled = state.submissionPage <= 1;
  $('#subNext').disabled = state.submissionPage >= pageCount;
  $('#subPageInfo').textContent = `Страница ${state.submissionPage} из ${pageCount}`;
}

function submissionItem(sub) {
  const status = STATUS_LABEL[sub.status] || sub.status;
  const preview = sub.photoPath ? state.previews[sub.photoPath] : null;
  const actions = [];
  if (['Created', 'PhotoInvalid', 'PhotoAttached'].includes(sub.status)) {
    actions.push(`<button class="btn ghost small" data-sub="photo" data-id="${sub.id}">${sub.status === 'Created' ? 'Загрузить фото' : 'Заменить фото'}</button>`);
  }
  if (sub.status === 'PhotoAttached') {
    actions.push(`<button class="btn small" data-sub="validate" data-id="${sub.id}">Проверить фото</button>`);
  }
  if (sub.status === 'PhotoInvalid') {
    actions.push(`<button class="btn small" data-sub="resubmit" data-id="${sub.id}">Отправить повторно</button>`);
  }
  const history = state.photoHistory[sub.id] || [];
  const historyHtml = history.length
    ? `<div class="muted">Мои последние фото (${history.length} из 3):</div>
       <div class="item-actions">${history.map((entry) => `<img class="thumb" src="${esc(entry.preview)}" alt="Версия фото ${esc(entry.version)}" title="${esc(entry.version)}">`).join('')}</div>`
    : '';
  return `<div class="item">
    <div class="item-head"><span class="item-title">Решение #${sub.id} · ${esc(sub.teamId)}</span><span class="badge">${esc(status)}</span></div>
    <div class="muted">Форма ${sub.formId} · задача ${sub.taskId}</div>
    <div class="item-answer">${esc(sub.answer)}</div>
    ${preview ? `<img class="thumb" src="${esc(preview)}" alt="Фотография решения">` : ''}
    ${historyHtml}
    ${actions.length ? `<div class="item-actions">${actions.join('')}</div>` : ''}
  </div>`;
}

function openPhotoDialog(id) {
  const sub = state.submissions.find((s) => s.id === id);
  const form = $('#photoForm');
  form.reset();
  form.elements.submissionId.value = id;
  form.elements.photoFormId.value = sub ? sub.formId : '';
  state.pendingPhoto = null;
  state.pendingFile = null;
  state.photoSelectSeq += 1;
  $('#photoPreview').innerHTML = '';
  $('#photoDialog').showModal();
}

function openValidateDialog(id) {
  const sub = state.submissions.find((s) => s.id === id);
  const form = $('#validateForm');
  form.reset();
  form.elements.submissionId.value = id;
  // Подтверждается ровно та версия файла, которую вернул сервер в списке решений.
  // Предпросмотр загружается с сервера по этой же версии; до его показа подтверждение заблокировано.
  const version = sub?.photoPath || '';
  form.elements.photoVersion.value = version;
  form.dataset.shownVersion = '';
  const confirmButton = form.querySelector('.btn.primary');
  confirmButton.disabled = true;
  const box = $('#validatePreview');
  if (!version) {
    box.innerHTML = '<div class="photo-empty">Фото не найдено. Обновите список решений.</div>';
  } else {
    const img = document.createElement('img');
    img.className = 'thumb';
    img.alt = 'Фотография решения';
    img.addEventListener('load', () => {
      if (form.elements.photoVersion.value !== version) return; // диалог уже открыт для другой версии
      form.dataset.shownVersion = version;
      confirmButton.disabled = false;
    });
    img.addEventListener('error', () => {
      if (form.elements.photoVersion.value !== version) return;
      box.innerHTML = '<div class="photo-error">Не удалось показать эту версию фото: возможно, его заменили в другой вкладке. Обновите список решений.</div>';
    });
    box.replaceChildren(img);
    setProtectedPhoto(img, `/api/submissions/${id}/photo?version=${encodeURIComponent(version)}`)
      .catch(() => {
        if (form.elements.photoVersion.value === version)
          box.innerHTML = '<div class="photo-error">Не удалось показать эту версию фото: возможно, его заменили в другой вкладке. Обновите список решений.</div>';
      });
  }
  $('#validateDialog').showModal();
}

function openResubmitDialog(id) {
  const sub = state.submissions.find((s) => s.id === id);
  const form = $('#resubmitForm');
  form.elements.submissionId.value = id;
  form.elements.answer.value = sub ? sub.answer : '';
  $('#resubmitDialog').showModal();
}

/* =====================================================================
   ОРГАНИЗАТОР
   ===================================================================== */

async function loadOrganizer() {
  const generation = state.sessionGeneration;
  const isCurrent = () => generation === state.sessionGeneration;
  showView('organizer');
  updateDemoInfo();
  try {
    const queueUrl = state.queueTaskId ? `/checks/queue?taskId=${state.queueTaskId}` : '/checks/queue';
    const resultsParams = new URLSearchParams({
      page: String(state.resultsPage), pageSize: String(state.resultsPageSize),
    });
    if (state.resultsSubmissionId) resultsParams.set('submissionId', String(state.resultsSubmissionId));
    const [judges, queue, resultsResponse] = await Promise.all([
      api('/judges'), api(queueUrl), api(`/results?${resultsParams}`)]);
    if (!isCurrent()) return;
    state.judges = judges;
    state.queue = queue;
    if (Array.isArray(resultsResponse)) {
      state.results = resultsResponse;
      state.resultsTotal = resultsResponse.length;
    } else {
      state.results = resultsResponse.items || [];
      state.resultsPage = resultsResponse.page ?? state.resultsPage;
      state.resultsTotal = resultsResponse.totalCount ?? state.results.length;
    }
  } catch (error) {
    if (!isCurrent()) return;
    toast('Сервер недоступен: ' + error.message, true);
  }
  if (!isCurrent()) return;
  renderOrganizer();
}

async function loadResultsPage(delta) {
  state.resultsPage = Math.max(1, state.resultsPage + delta);
  await loadOrganizer();
}

async function recheckTask(taskId, comment) {
  if (!taskId) throw new Error('Укажите задачу.');
  const value = String(comment || '').trim();
  if (!value) throw new Error('Комментарий модератора обязателен.');
  return api('/checks/recheck-task', 'POST', { taskId: Number(taskId), moderatorComment: value });
}

async function recheckSingle(checkId, comment) {
  const value = String(comment || '').trim();
  if (!value) throw new Error('Комментарий модератора обязателен.');
  return api(`/checks/${checkId}/recheck`, 'POST', { moderatorComment: value });
}

function renderOrganizer() {
  $('#queueTaskFilter').value = state.queueTaskId ? String(state.queueTaskId) : '';
  $('#judgeInfo').textContent = state.judges.length ? `всего: ${state.judges.length}` : '';
  $('#judgeList').innerHTML = state.judges.length
    ? state.judges.map((j) => `<div class="item">
        <div class="item-head"><span class="item-title">#${j.id} · ${esc(j.name)}</span>
        <span class="badge">${j.role === 'SeniorJudge' ? 'старшее жюри' : 'жюри'}${j.isAvailable ? ' · доступен' : ' · недоступен'}</span></div>
        <div class="item-actions"><button class="btn ghost small" data-judge="availability" data-id="${j.id}" data-available="${!j.isAvailable}">${j.isAvailable ? 'Сделать недоступным' : 'Сделать доступным'}</button></div>
      </div>`).join('')
    : '<p class="muted">Членов жюри пока нет.</p>';

  $('#assignJudge').innerHTML = '<option value="">Выберите жюри</option>'
    + state.judges.map((j) => `<option value="${j.id}">${esc(j.name)} · ${j.role === 'SeniorJudge' ? 'старшее' : 'жюри'}</option>`).join('');

  $('#queueInfo').textContent = state.queue.length ? `в очереди: ${state.queue.length}` : '';
  $('#queueList').innerHTML = state.queue.length
    ? state.queue.map(queueItem).join('')
    : '<p class="muted">Очередь пуста.</p>';
  $$('#queueList img[data-photo-src]').forEach((img) => {
    setProtectedPhoto(img, img.dataset.photoSrc).catch(() => { img.hidden = true; });
  });

  $('#resultInfo').textContent = state.resultsTotal ? `всего: ${state.resultsTotal}` : '';
  $('#resultList').innerHTML = state.results.length
    ? state.results.map(resultItem).join('')
    : '<p class="muted">Результатов пока нет.</p>';
  const resultsPageCount = Math.max(1, Math.ceil((state.resultsTotal || 0) / state.resultsPageSize));
  const pagination = $('#resPagination');
  if (pagination) pagination.hidden = state.resultsTotal <= state.resultsPageSize;
  const prev = $('#resPrev'); if (prev) prev.disabled = state.resultsPage <= 1;
  const next = $('#resNext'); if (next) next.disabled = state.resultsPage >= resultsPageCount;
  const info = $('#resPageInfo');
  if (info) info.textContent = `Страница ${state.resultsPage} из ${resultsPageCount}`;
}

function queueItem(check) {
  const src = photoSrc(check.photoUrl);
  const extra = [];
  if (check.attempt) extra.push('попытка ' + check.attempt);
  if (check.isManual) extra.push('ручной ввод');
  const notes = [];
  if (check.taskCondition) notes.push(`<div class="muted">Условие: ${esc(check.taskCondition)}</div>`);
  if (check.moderatorComment) notes.push(`<div class="moderator-comment">Комментарий модератора: ${esc(check.moderatorComment)}</div>`);
  if (check.manualNote) notes.push(`<div class="muted">Примечание: ${esc(check.manualNote)}</div>`);
  return `<div class="item">
    <div class="item-head"><span class="item-title">Работа #${check.id} · задача ${check.taskId}</span>
      <span class="badge">${esc(STATUS_LABEL[check.status] || check.status)}${extra.length ? ' · ' + esc(extra.join(' · ')) : ''}</span></div>
    <div class="item-answer">${esc(check.answer)}</div>
    <div class="muted">Эталон: ${esc(check.correctAnswer)}</div>
    ${notes.join('')}
    ${src ? `<img class="thumb" data-photo-src="${esc(src)}" alt="Фотография работы">` : ''}
    <div class="item-actions">
      <button class="btn small" data-queue="assign" data-id="${check.id}">Назначить выбранному</button>
      ${check.status === 'Escalated' ? `<button class="btn ghost small" data-queue="escalate" data-id="${check.id}">Найти свободного старшего</button>` : ''}
    </div>
  </div>`;
}

function resultItem(result) {
  return `<div class="item">
    <div class="item-head"><span class="item-title">Результат #${result.id} · решение #${result.submissionId}</span>
      <span class="badge ${result.isCorrect ? 'done' : 'bad'}">${result.isCorrect ? 'зачёт' : 'незачёт'}</span>${result.isSuperseded ? ' <span class="badge">заменён</span>' : ''}</div>
    <div class="muted">${result.pointsAwarded} балл. · ${new Date(result.createdAt).toLocaleString('ru-RU')}</div>
    ${result.isSuperseded ? '' : `<div class="item-actions"><button class="btn ghost small" data-recheck="${result.checkRequestId}">Перепроверить</button></div>`}
  </div>`;
}

/* =====================================================================
   СОБЫТИЯ
   ===================================================================== */

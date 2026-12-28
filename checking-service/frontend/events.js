$('#loginForm').addEventListener('submit', (event) => {
  event.preventDefault();
  const form = event.currentTarget;
  const name = form.elements.name.value.trim();
  if (!name) { form.elements.name.focus(); return; }
  startSession({ name, role: form.elements.role.value });
});

$('#logoutBtn').addEventListener('click', logout);
$('#okBtn').addEventListener('click', () => decide(true));
$('#noBtn').addEventListener('click', () => decide(false));
$('#prevBtn').addEventListener('click', () => go(state.idx - 1));
$('#nextBtn').addEventListener('click', () => go(state.idx + 1));
$('#escalateBtn').addEventListener('click', passToSenior);
$('#extendAssignmentBtn').addEventListener('click', extendAssignmentTime);
$('#judgeTaskFilter').addEventListener('change', (event) => setTaskFilter(event.currentTarget.value));
$('#queueTaskFilter').addEventListener('change', async (event) => {
  state.queueTaskId = Number(event.currentTarget.value) || null;
  try { await loadOrganizer(); } catch (error) { toast(error.message, true); }
});

// Ключ идемпотентности ручного ввода: один на операцию; при потере ответа повтор
// отправляет тот же ключ и сервер возвращает исходную квитанцию. Изменение данных формы — новая операция.
let manualIdempotencyKey = null;
let manualIdempotencyFingerprint = '';
function manualOperationKey(fingerprint) {
  if (manualIdempotencyKey && manualIdempotencyFingerprint === fingerprint) return manualIdempotencyKey;
  const uuid = (typeof crypto !== 'undefined' && crypto.randomUUID) ? crypto.randomUUID()
    : `manual-${Date.now()}-${Math.random().toString(36).slice(2)}`;
  manualIdempotencyKey = uuid;
  manualIdempotencyFingerprint = fingerprint;
  return uuid;
}

$('#resPrev').addEventListener('click', () => loadResultsPage(-1));
$('#resNext').addEventListener('click', () => loadResultsPage(1));
$('#resultSearchForm').addEventListener('submit', async (event) => {
  event.preventDefault();
  const value = event.currentTarget.elements.submissionId.value;
  state.resultsSubmissionId = value ? Number(value) : null;
  state.resultsPage = 1;
  try { await loadOrganizer(); } catch (error) { toast(error.message, true); }
});

$('#manualForm').addEventListener('submit', async (event) => {
  event.preventDefault();
  const form = event.currentTarget;
  let file = form.elements.photo.files && form.elements.photo.files[0];
  const fingerprint = [form.elements.teamId.value.trim(), form.elements.gameId.value,
    form.elements.taskId.value, form.elements.answer.value, form.elements.note.value,
    file ? `${file.name}:${file.size}` : ''].join('|');
  try {
    const data = new FormData();
    data.append('teamId', form.elements.teamId.value.trim());
    data.append('gameId', form.elements.gameId.value);
    data.append('taskId', form.elements.taskId.value);
    data.append('answer', form.elements.answer.value);
    data.append('note', form.elements.note.value);
    data.append('idempotencyKey', manualOperationKey(fingerprint));
    if (file) {
      file = await compressPhotoFile(file);
      data.append('photo', file);
    }
    await api('/manual/submissions', 'POST', data);
    manualIdempotencyKey = null;
    manualIdempotencyFingerprint = '';
    form.reset();
    await loadOrganizer();
    toast('Работа с нечитаемого бланка добавлена в очередь.');
  } catch (error) { toast(error.message, true); }
});

$('#recheckForm').addEventListener('submit', async (event) => {
  event.preventDefault();
  const form = event.currentTarget;
  try {
    const result = await recheckTask(form.elements.taskId.value, form.elements.comment.value);
    await loadOrganizer();
    toast(`Перепроверка запущена: новых проверок ${result.requeued}.`);
  } catch (error) { toast(error.message, true); }
});

$('#doneRefresh').addEventListener('click', async () => {
  try {
    const added = await fetchServerWork();
    if (added) { restorePosition(); renderCheck(); toast('Получены новые работы.'); }
    else { renderCheck(); toast('Новых работ нет.'); }
  } catch (error) { toast(error.message, true); }
});
$('#doneBack').addEventListener('click', () => go(state.pool.length - 1));
$('#doneDemo').addEventListener('click', () => createDemo(100));

$('#demoCreateBtn').addEventListener('click', () => createDemo(100));
$('#demoClearBtn').addEventListener('click', clearDemo);
$('#demoResetBtn').addEventListener('click', resetProgress);

$('#submitForm').elements.catalog.addEventListener('change', describeCatalog);
$('#subPrev').addEventListener('click', () => loadParticipant(state.submissionPage - 1));
$('#subNext').addEventListener('click', () => loadParticipant(state.submissionPage + 1));
$('#submitForm').addEventListener('submit', async (event) => {
  event.preventDefault();
  const form = event.currentTarget;
  const entry = state.catalog.find((c) => String(c.formId) === form.elements.catalog.value);
  if (!entry) { toast('Выберите форму.', true); return; }
  try {
    await api('/submissions', 'POST', {
      teamId: form.elements.teamId.value,
      gameId: entry.gameId,
      formId: entry.formId,
      taskId: entry.taskId,
      answer: form.elements.answer.value,
    });
    form.reset();
    await loadParticipant(1);
    toast('Решение отправлено. Теперь загрузите фотографию.');
  } catch (error) { toast(error.message, true); }
});

$('#photoForm').elements.file.addEventListener('change', async (event) => {
  const file = event.target.files[0];
  const seq = ++state.photoSelectSeq;
  state.pendingPhoto = null;
  state.pendingFile = null;
  $('#photoPreview').innerHTML = '';
  if (!file) return;
  const prepared = await compressPhotoFile(file);
  if (seq !== state.photoSelectSeq) return;
  state.pendingFile = prepared;
  const reader = new FileReader();
  reader.onload = () => {
    if (seq !== state.photoSelectSeq) return;
    state.pendingPhoto = reader.result;
    $('#photoPreview').innerHTML = `<img class="thumb" src="${esc(reader.result)}" alt="Предпросмотр фотографии">`;
  };
  reader.readAsDataURL(prepared);
});

$('#photoForm').addEventListener('submit', async (event) => {
  event.preventDefault();
  const form = event.currentTarget;
  const file = state.pendingFile || form.elements.file.files[0];
  if (!file) { toast('Выберите файл.', true); return; }
  const id = Number(form.elements.submissionId.value);
  const data = new FormData();
  data.append('file', file);
  data.append('photoFormId', form.elements.photoFormId.value);
  try {
    const updated = await api(`/submissions/${id}/photo`, 'POST', data);
    if (state.pendingPhoto && updated?.photoPath) {
      state.previews[updated.photoPath] = state.pendingPhoto;
      state.photoHistory[id] = rememberPhotoVersion(id, updated.photoPath, state.pendingPhoto);
    }
    $('#photoDialog').close();
    await loadParticipant();
    toast('Фото загружено. Подтвердите читаемость.');
  } catch (error) {
    $('#photoDialog').close();
    await loadParticipant();
    toast(error.message, true);
  }
});

$('#validateForm').addEventListener('submit', async (event) => {
  event.preventDefault();
  const form = event.currentTarget;
  const id = Number(form.elements.submissionId.value);
  if (!form.elements.photoVersion.value || form.dataset.shownVersion !== form.elements.photoVersion.value) {
    toast('Дождитесь показа фото: подтвердить можно только ту версию, которая видна в предпросмотре.', true);
    return;
  }
  try {
    await api(`/submissions/${id}/validate-photo`, 'POST', {
      photoVersion: form.elements.photoVersion.value,
      isPhotoReadable: form.elements.readable.checked,
      isAnswerVisible: form.elements.visible.checked,
    });
    $('#validateDialog').close();
    await loadParticipant();
    toast('Фото подтверждено, работа попала в очередь жюри.');
  } catch (error) {
    $('#validateDialog').close();
    toast(error.message, true);
    await loadParticipant();
  }
});

$('#resubmitForm').addEventListener('submit', async (event) => {
  event.preventDefault();
  const form = event.currentTarget;
  const id = Number(form.elements.submissionId.value);
  try {
    await api(`/submissions/${id}/resubmit`, 'POST', { answer: form.elements.answer.value });
    $('#resubmitDialog').close();
    await loadParticipant();
    toast('Ответ обновлён. Загрузите новое фото.');
  } catch (error) { toast(error.message, true); }
});

$('#judgeForm').addEventListener('submit', async (event) => {
  event.preventDefault();
  const form = event.currentTarget;
  try {
    await api('/judges', 'POST', {
      name: form.elements.name.value,
      role: form.elements.role.value,
      isAvailable: form.elements.available.checked,
    });
    form.reset();
    await loadOrganizer();
    toast('Член жюри добавлен.');
  } catch (error) { toast(error.message, true); }
});

/* делегирование кликов по динамическим спискам */
document.addEventListener('click', async (event) => {
  const closer = event.target.closest('[data-close]');
  if (closer) { closer.closest('dialog').close(); return; }

  const subButton = event.target.closest('[data-sub]');
  if (subButton) {
    const id = Number(subButton.dataset.id);
    if (subButton.dataset.sub === 'photo') openPhotoDialog(id);
    if (subButton.dataset.sub === 'validate') openValidateDialog(id);
    if (subButton.dataset.sub === 'resubmit') openResubmitDialog(id);
    return;
  }

  const judgeButton = event.target.closest('[data-judge]');
  if (judgeButton) {
    judgeButton.disabled = true;
    try {
      await api(`/judges/${Number(judgeButton.dataset.id)}/availability`, 'PUT', {
        isAvailable: judgeButton.dataset.available === 'true',
      });
      await loadOrganizer();
      toast('Доступность обновлена; незавершённая работа освобождена для переназначения.');
    } catch (error) {
      toast(error.message, true);
      judgeButton.disabled = false;
    }
    return;
  }

  const queueButton = event.target.closest('[data-queue]');
  if (queueButton) {
    if (queueButton.disabled) return;
    const id = Number(queueButton.dataset.id);
    const isAssign = queueButton.dataset.queue === 'assign';
    let judgeId = 0;
    if (isAssign) {
      judgeId = Number($('#assignJudge').value);
      // Проверяем обязательный параметр до блокировки кнопки и до fetch.
      if (!judgeId) { toast('Сначала выберите жюри.', true); return; }
    }
    queueButton.disabled = true;
    try {
      if (isAssign) await api(`/checks/${id}/assign`, 'POST', { judgeId });
      else await api(`/checks/${id}/escalate`, 'POST');
      await loadOrganizer();
      toast('Готово.');
    } catch (error) {
      toast(error.message, true);
    } finally {
      // Восстанавливаем кнопку после ошибки валидации, API или сети. На
      // успешном loadOrganizer новый DOM уже содержит доступные кнопки.
      queueButton.disabled = false;
    }
    return;
  }

  const recheckButton = event.target.closest('[data-recheck]');
  if (recheckButton) {
    const form = $('#recheckForm');
    let comment = form.elements.comment.value.trim();
    if (!comment && window.prompt) {
      comment = (window.prompt('Комментарий модератора для перепроверки:') || '').trim();
    }
    if (!comment) { toast('Комментарий модератора обязателен для перепроверки.', true); return; }
    recheckButton.disabled = true;
    try {
      await recheckSingle(Number(recheckButton.dataset.recheck), comment);
      await loadOrganizer();
      toast('Работа возвращена на перепроверку.');
    } catch (error) {
      toast(error.message, true);
      recheckButton.disabled = false;
    }
    return;
  }

  const thumb = event.target.closest('.thumb');
  if (thumb && thumb.src) openZoom(thumb.src);
});

$('#zoomDialog').addEventListener('click', () => $('#zoomDialog').close());

/* клавиатура: 1 — зачёт, 2 — незачёт, ←/→ — переход между работами */
document.addEventListener('keydown', (event) => {
  if (event.key === 'Escape') return;
  const tag = event.target.tagName;
  if (tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT') return;
  if (document.querySelector('dialog[open]')) return;
  if ($('#checkView').hidden) return;
  if (event.key === '1') { event.preventDefault(); decide(true); }
  else if (event.key === '2') { event.preventDefault(); decide(false); }
  else if (event.key === 'ArrowRight') { event.preventDefault(); go(state.idx + 1); }
  else if (event.key === 'ArrowLeft') { event.preventDefault(); go(state.idx - 1); }
});

/* --------------------------------------------------------------- запуск */

function boot() {
  state.decisions = readLS(LS.decisions, {});
  state.demo = readLS(LS.demo, []);
  state.photoHistory = readPhotoHistoryMap();
  state.catalog = [];
  $('#loginForm').elements.name.value = readLS(LS.lastName, '');
  const user = readLS(LS.user, null);
  if (user && user.name && ROLE_LABEL[user.role]) { state.user = user; enterApp(); }
  else { $('#loginView').hidden = false; $('#appView').hidden = true; }
}

boot();
